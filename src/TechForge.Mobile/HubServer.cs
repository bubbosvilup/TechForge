using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using TechForge.AI;
using TechForge.Core;
namespace TechForge.Mobile;

public sealed record CreateCaseRequest(Guid SubmissionId,string Title);
public sealed record MessageRequest(Guid SubmissionId,string Text);
public sealed record PairRequest(string Code,string Name,bool RepairOnly=false);
public sealed record PrepareRequest(Guid TriggerId,Guid[] Images,bool Retry=false,Guid? InvestigationId=null);
public sealed record ApproveRequest(Guid ReviewId,string EvidenceText,string UserText,bool ImagesApproved);
public sealed record OutgoingReview(Guid ReviewId,Guid CaseId,string Provider,string Model,string MemoryModel,string Instructions,string EvidenceText,string UserText,string Prices,DateTimeOffset ExpiresAt,Guid[] Images);

/// <summary>Embedded Kestrel. Uses the exact repository/attachment/engine instances owned by WPF.</summary>
public sealed partial class HubServer(IRepairRepository repository,IAttachmentService attachments,AiEngine engine,DeviceSessions sessions,HubEvents events,TimeProvider? time=null,IDeviceReferenceCatalog? deviceCatalog=null,IManufacturerDocumentation? documentation=null) : IAsyncDisposable,IDisposable
{
    private DateTimeOffset Now=>(time??TimeProvider.System).GetUtcNow();
    private WebApplication? app;
    private X509Certificate2? certificate;
    private CancellationTokenSource? lifetime;
    private readonly SemaphoreSlim lifecycle=new(1,1),commands=new(1,1),uploads=new(2,2),downloads=new(2,2),preparations=new(2,2);
    private readonly ConcurrentDictionary<Guid,(Guid Session,PreparedTurn Turn,DateTimeOffset Expires)> reviews=new();
    private readonly ConcurrentDictionary<Guid,Task> tasks=new();
    public bool Running=>app is not null;
    public bool IsTransitioning { get; private set; }
    public string Endpoint { get; private set; }="";
    public string Status { get; private set; }="Fermo; nessuna porta aperta.";
    public event Action? Changed;
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){MaxDepth=20};
    public async Task StartAsync(HubNetworkOptions options,CancellationToken token=default)
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            IsTransitioning=true;
            if(app is not null)return;
            options=new(){BindAddress=options.BindAddress,Port=options.Port,EnableLan=options.EnableLan,EnableLoopbackHttps=options.EnableLoopbackHttps,HostName=options.HostName,CertificateThumbprint=options.CertificateThumbprint,CertificateInLocalMachine=options.CertificateInLocalMachine};
            var address=options.ValidateAddress();
            if(options.EnableLan||options.EnableLoopbackHttps)
            {
                certificate=await Task.Run(options.LoadCertificate,token).ConfigureAwait(false);
                var addresses=await Dns.GetHostAddressesAsync(options.HostName,token).ConfigureAwait(false);
                if(!addresses.Contains(address))throw new ArgumentException("Il nome HTTPS non risolve verso l'indirizzo selezionato.");
            }
            var addressUri=new Uri($"{(options.EnableLan||options.EnableLoopbackHttps?"https":"http")}://{options.HostName}:{options.Port}");
            var origin=new UriBuilder(addressUri.Scheme,addressUri.IdnHost,addressUri.Port).Uri.GetLeftPart(UriPartial.Authority);
            var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{ApplicationName=typeof(HubServer).Assembly.FullName,EnvironmentName="Production",Args=[]});
            // No environment URL/Kestrel endpoints, telemetry, reverse proxies or request/token logs.
            builder.Configuration.Sources.Clear();builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k=>
            {
                k.AddServerHeader=false;k.Limits.MaxConcurrentConnections=64;k.Limits.MaxRequestBodySize=25*1024*1024;k.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(15);
                k.Listen(address,options.Port,l=>{if(certificate is not null)l.UseHttps(certificate,h=>h.SslProtocols=SslProtocols.Tls12|SslProtocols.Tls13);});
            });
            builder.Services.AddRateLimiter(o=>
            {
                o.RejectionStatusCode=429;
                o.OnRejected=async(context,cancel)=>{context.HttpContext.Response.Headers.RetryAfter="60";await context.HttpContext.Response.WriteAsJsonAsync(new{error="Limite richieste raggiunto. Attendere un minuto e riprovare esplicitamente."},cancel);};
                o.GlobalLimiter=PartitionedRateLimiter.Create<HttpContext,string>(_=>RateLimitPartition.GetFixedWindowLimiter("all",_=>new(){PermitLimit=1200,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
                o.AddPolicy("pair",c=>RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString()??"unknown",_=>new(){PermitLimit=5,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
            });
            var web=builder.Build();lifetime=new();
            web.Use(async(c,next)=>
            {
                c.Response.Headers.CacheControl="no-store, max-age=0";c.Response.Headers.Pragma="no-cache";
                c.Response.Headers["X-Content-Type-Options"]="nosniff";c.Response.Headers["Referrer-Policy"]="no-referrer";c.Response.Headers["X-Frame-Options"]="DENY";
                c.Response.Headers["Content-Security-Policy"]="default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
                c.Response.Headers["Permissions-Policy"]="camera=(self), microphone=(), geolocation=()";
                try
                {
                    if(!string.Equals(c.Request.Host.Value,new Uri(origin).Authority,StringComparison.OrdinalIgnoreCase)||!options.EnableLan&&!IPAddress.IsLoopback(c.Connection.RemoteIpAddress!))throw new HubAccessException(403,"Host o indirizzo non autorizzato.");
                    if(options.EnableLan&&c.Connection.RemoteIpAddress is {} remote&&!IPAddress.IsLoopback(remote)&&!HubNetworkOptions.IsPrivateAddress(remote))throw new HubAccessException(403,"Client esterno alla rete privata del laboratorio.");
                    if((options.EnableLan||options.EnableLoopbackHttps)&&!c.Request.IsHttps)throw new HubAccessException(403,"HTTPS obbligatorio per questa modalità.");
                    var requestOrigin=c.Request.Headers.Origin.ToString();
                    if(requestOrigin.Length>0&&!string.Equals(requestOrigin,origin,StringComparison.OrdinalIgnoreCase)||c.Request.Headers["Sec-Fetch-Site"]=="cross-site")throw new HubAccessException(403,"Origine non autorizzata.");
                    c.Items["transportCancellation"]=c.RequestAborted;
                    var changing=c.Request.Method is not "GET" and not "HEAD";
                    if(changing&&!string.Equals(requestOrigin,origin,StringComparison.OrdinalIgnoreCase))throw new HubAccessException(403,"Origine richiesta mancante o non valida.");
                    var limits=c.Features.Get<IHttpMaxRequestBodySizeFeature>();
                    if(limits is {IsReadOnly:false})limits.MaxRequestBodySize=c.Request.Path.Value?.EndsWith("/attachments",StringComparison.Ordinal)==true?25*1024*1024:512*1024;
                    if(c.Request.Path.StartsWithSegments("/api")&&c.Request.Path!="/api/pair")
                    {
                        var device=sessions.Find(c.Request.Cookies["tf-session"],pending:c.Request.Path=="/api/session"||c.Request.Path=="/api/disconnect")??throw new HubAccessException(401,"Dispositivo non autorizzato o sessione scaduta.");
                        c.Items["device"]=device;
                        if(changing&&!Fixed(device.Csrf,c.Request.Headers["X-TechForge-CSRF"].ToString()))throw new HubAccessException(403,"Conferma CSRF non valida.");
                    }
                    if(c.Items["device"] is DeviceSession activeSession)
                    {
                        using var requestLifetime=CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted,activeSession.Cancellation);
                        c.RequestAborted=requestLifetime.Token;await next(c);
                    }
                    else await next(c);
                }
                catch(HubAccessException ex){await Error(c,ex.Status,ex.Message);}
                catch(ProviderException ex){await Error(c,409,ex.Message);}
                catch(ArgumentException ex){await Error(c,400,ex.Message);}
                catch(InvalidOperationException){await Error(c,409,"Operazione in conflitto con lo stato corrente; ricaricare.");}
                catch(StorageException){await Error(c,409,"Modifica concorrente o dati non disponibili. Conservare la bozza e riprovare con lo stesso identificatore.");}
                catch(OperationCanceledException){if(!c.Response.HasStarted)c.Response.StatusCode=499;}
                catch(BadHttpRequestException ex){await Error(c,ex.StatusCode,ex.StatusCode==413?"Richiesta o file oltre i limiti consentiti.":"Richiesta non valida.");}
                catch{await Error(c,500,"Operazione Hub non riuscita. Nessun dettaglio interno o credenziale esposto.");}
            });
            web.UseRateLimiter();
            foreach(var (route,file,type) in new[]{("/","index.html","text/html; charset=utf-8"),("/capture","index.html","text/html; charset=utf-8"),("/app.css","app.css","text/css; charset=utf-8"),("/capture.css","capture.css","text/css; charset=utf-8"),("/app.js","app.js","text/javascript; charset=utf-8")})
            {
                var content=ReadAsset(file);web.MapGet(route,()=>Results.Bytes(content,type));
            }
            web.MapPost("/api/pair",(PairRequest input,HttpContext c)=>
            {
                var (tokenValue,device)=sessions.Redeem(input.Code,input.Name,c.Connection.RemoteIpAddress!.ToString(),input.RepairOnly);
                c.Response.Cookies.Append("tf-session",tokenValue,new CookieOptions{HttpOnly=true,Secure=options.EnableLan||options.EnableLoopbackHttps,SameSite=SameSiteMode.Strict,Path="/",IsEssential=true});
                return Results.Json(SessionView(device));
            }).RequireRateLimiting("pair");
            web.MapGet("/api/session",(HttpContext c)=>Results.Json(SessionView(Device(c))));
            web.MapPost("/api/disconnect",async(HttpContext c)=>{var device=Device(c);sessions.Revoke(device.Id);await PauseDisconnectedInvestigation(device);c.Response.Cookies.Delete("tf-session");return Results.NoContent();});
            web.MapGet("/api/cases",async(HttpContext c)=>
            {
                var device=Device(c);sessions.RequireConversationAccess(device);
                var cases=await repository.SearchAsync(new(),c.RequestAborted);sessions.RequireConversationAccess(device);
                return Results.Json(cases.Select(x=>new{x.Id,x.Title,x.Reference,x.UpdatedAtUtc,x.IsArchived}));
            });
            web.MapPost("/api/cases",async(CreateCaseRequest input,HttpContext c)=>
            {
                var device=Device(c);sessions.RequireConversationAccess(device);if(input.SubmissionId==Guid.Empty)throw new ArgumentException("Identificatore invio mancante.");
                await commands.WaitAsync(c.RequestAborted);try
                {
                    var item=await repository.GetAsync(input.SubmissionId,c.RequestAborted);
                    if(item is null){sessions.RequireConversationAccess(device);item=await repository.SaveAsync(new(){Id=input.SubmissionId,Title=input.Title,IsTitleProvisional=true},c.RequestAborted);}
                    sessions.RequireConversationAccess(device);return Results.Json(new{item.Id,item.Title,item.Reference});
                }finally{commands.Release();}
            });
            web.MapGet("/api/cases/{caseId:guid}",async(Guid caseId,HttpContext c)=>
            {
                var item=await Case(Device(c),caseId,c.RequestAborted);var retryTrigger=await engine.RetryTriggerAsync(caseId,c.RequestAborted);sessions.Require(Device(c),caseId);
                return Results.Json(new{item.Id,item.Title,item.Reference,item.Revision,item.IsArchived,Messages=item.Messages.OrderBy(m=>m.Sequence).Select(m=>new{m.Id,m.RepairCaseId,m.CreatedAtUtc,m.Content,m.Role,
                    m.Kind,m.ContentType,m.Evidence,m.Sequence,m.Source,m.Completion,m.AiRequestId,m.Provider,m.Model,m.Citations,m.AttachmentIds}),Attachments=item.Attachments.Select(AttachmentView),Memory=item.Memory.Where(m=>m.State is not MemoryState.Rejected and not MemoryState.Superseded),Running=engine.IsRunning(caseId),RetryTriggerId=retryTrigger});
            });
            web.MapPost("/api/cases/{caseId:guid}/messages",async(Guid caseId,MessageRequest input,HttpContext c)=>
            {
                var device=Device(c);sessions.Require(device,caseId);
                if(input.SubmissionId==Guid.Empty||string.IsNullOrWhiteSpace(input.Text)||input.Text.Length>100000)throw new ArgumentException("Messaggio vuoto, troppo lungo o identificatore mancante.");
                await commands.WaitAsync(c.RequestAborted);try
                {
                    for(var attempt=0;;attempt++)
                    {
                        var item=await Case(device,caseId,c.RequestAborted);var existing=item.Messages.SingleOrDefault(m=>m.Id==input.SubmissionId);
                        if(existing is not null){if(existing.Role!=ChatRole.Technician||existing.Kind!=MessageKind.UserMessage||existing.Content!=input.Text.Trim())throw new HubAccessException(409,"Identificatore gia usato per un altro messaggio.");return Results.Json(existing);}
                        if(item.IsArchived)throw new HubAccessException(409,"Riaprire la conversazione archiviata su Hub.");
                        var message=new ChatMessage{Id=input.SubmissionId,RepairCaseId=caseId,Content=input.Text.Trim(),Role=ChatRole.Technician,Kind=MessageKind.UserMessage,Source=$"{(device.IsWorkbench?"Workbench":device.Profile==DeviceProfile.ChatPhoto?"Capture":"Web")}:{device.Id}"};item.Messages.Add(message);sessions.Require(device,caseId);
                        try{var saved=await repository.SaveAsync(item,c.RequestAborted);return Results.Json(saved.Messages.Single(m=>m.Id==input.SubmissionId));}
                        catch(StorageException) when(attempt<2){/* Retry local writes only, never inference. */}
                    }
                }finally{commands.Release();}
            });
            web.MapPost("/api/cases/{caseId:guid}/attachments",async(Guid caseId,HttpContext c)=>
            {
                var device=Device(c);await Case(device,caseId,c.RequestAborted);
                if(!Guid.TryParse(c.Request.Headers["X-Submission-Id"],out var submission))throw new ArgumentException("Identificatore invio mancante.");
                if(!await uploads.WaitAsync(0,c.RequestAborted))throw new HubAccessException(429,"Due upload gia attivi. Riprovare esplicitamente.");
                try
                {
                    using var cancel=CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted,device.Cancellation,lifetime!.Token);cancel.CancelAfter(TimeSpan.FromMinutes(2));
                    var result=await attachments.ImportAsync(caseId,c.Request.Body,Uri.UnescapeDataString(c.Request.Headers["X-File-Name"].ToString()),c.Request.ContentType,$"{(device.IsWorkbench?"Workbench":device.Profile==DeviceProfile.ChatPhoto?"Capture":"Web")}:{device.Id}",cancel.Token,submission);
                    sessions.Require(device,caseId);return Results.Json(AttachmentView(result));
                }finally{uploads.Release();}
            });
            web.MapGet("/api/cases/{caseId:guid}/attachments/{attachmentId:guid}",async(Guid caseId,Guid attachmentId,HttpContext c)=>
            {
                var device=Device(c);var item=await Case(device,caseId,c.RequestAborted);var attachment=item.Attachments.SingleOrDefault(a=>a.Id==attachmentId)??throw new HubAccessException(404,"Allegato non disponibile.");
                await downloads.WaitAsync(c.RequestAborted);
                try
                {
                    var bytes=await attachments.ReadVerifiedAsync(caseId,attachmentId,c.RequestAborted);sessions.Require(device,caseId);
                    c.Response.Headers.ContentDisposition="inline";c.Response.ContentType=attachment.MediaType;c.Response.ContentLength=bytes.Length;
                    await c.Response.Body.WriteAsync(bytes,c.RequestAborted);return Results.Empty;
                }finally{downloads.Release();}
            });
            web.MapPost("/api/cases/{caseId:guid}/ai/prepare",async(Guid caseId,PrepareRequest input,HttpContext c)=>
            {
                var device=Device(c);var item=await Case(device,caseId,c.RequestAborted);if(input.Images is null||input.Images.Length>8)throw new ArgumentException("Massimo 8 immagini.");
                var investigation=input.InvestigationId is { } id ? RequireInvestigation(item,device,id) : null;
                if(investigation is not null)
                {
                    RequireRepair(device,caseId);
                    if(input.Retry || input.Images.Length>0 && input.TriggerId!=investigation.ObjectiveId)
                        throw new ArgumentException("Turno investigativo o immagini non validi.");
                    foreach(var stale in reviews.Where(r=>r.Value.Session==device.Id&&r.Value.Turn.InvestigationId==investigation.Id))
                        reviews.TryRemove(stale.Key,out _);
                }
                foreach(var old in reviews.Where(r=>r.Value.Expires<Now).Select(r=>r.Key))reviews.TryRemove(old,out _);
                if(reviews.Count>=32)throw new HubAccessException(429,"Troppe revisioni in attesa. Attendere la scadenza.");
                if(reviews.Count(r=>r.Value.Session==device.Id)>=2||!await preparations.WaitAsync(0,c.RequestAborted))throw new HubAccessException(429,"Revisioni o preparazioni gia attive. Attendere la scadenza.");
                PreparedTurn turn;
                try
                {
                    var technicianTrigger=investigation is not null && investigation.ResultIds.Contains(input.TriggerId)
                        ? investigation.ObjectiveId : input.TriggerId;
                    turn=await engine.PrepareAsync(caseId,technicianTrigger,input.Images,input.Retry,c.RequestAborted);
                }
                finally{preparations.Release();}
                sessions.Require(device,caseId);
                PrepareDiagnosticTools(turn,device);
                if(investigation is not null)
                {
                    ConfigureInvestigationTurn(turn,investigation,input.TriggerId,device);
                    IncludeInvestigationEvidence(turn,investigation,item);
                }
                if(reviews.Values.Sum(r=>r.Turn.Images.Sum(i=>(long)i.Bytes.Length))+turn.Images.Sum(i=>(long)i.Bytes.Length)>96*1024*1024)throw new HubAccessException(429,"Budget immagini in revisione esaurito. Attendere la scadenza.");
                var reviewId=Guid.NewGuid();var expires=Now.AddMinutes(5);reviews[reviewId]=(device.Id,turn,expires);
                return Results.Json(new OutgoingReview(reviewId,caseId,turn.Settings.Provider,turn.Settings.Model,turn.Settings.AutomaticMemory?turn.Settings.EffectiveMemoryModel:"disattivata",turn.Instructions,turn.EvidenceText,turn.UserText,turn.ProviderNotice+"\n"+PolicyNotice(turn.Settings),expires,turn.Images.Select(i=>i.AttachmentId).ToArray()));
            });
            web.MapPost("/api/cases/{caseId:guid}/ai/approve",async(Guid caseId,ApproveRequest input,HttpContext c)=>
            {
                var device=Device(c);await Case(device,caseId,c.RequestAborted);
                await commands.WaitAsync(c.RequestAborted);
                try
                {
                if(!reviews.TryGetValue(input.ReviewId,out var review)||review.Session!=device.Id||review.Turn.CaseId!=caseId||review.Expires<=Now)throw new HubAccessException(409,"Revisione non valida, scaduta o appartenente a un altro dispositivo/caso.");
                if(review.Turn.Images.Count>0&&!input.ImagesApproved)throw new HubAccessException(400,"Confermare le immagini selezionate.");
                if(input.EvidenceText is null||input.UserText is null)throw new HubAccessException(400,"Contenuto revisionato mancante.");
                if(input.EvidenceText.Length+input.UserText.Length+review.Turn.Instructions.Length>review.Turn.Settings.ContextCharacters)throw new HubAccessException(400,"Contesto oltre il budget configurato.");
                if(tasks.Count>=4||engine.IsRunning(caseId))throw new HubAccessException(409,"Richiesta AI gia attiva o limite Hub raggiunto. Nessun invio ripetuto.");
                if(!reviews.TryRemove(input.ReviewId,out _))throw new HubAccessException(409,"Approvazione gia utilizzata. Nessun nuovo invio.");
                if(review.Turn.InvestigationId is { } investigationId)
                {
                    await SaveInvestigation(caseId,item =>
                    {
                        var state=RequireInvestigation(item,device,investigationId);
                        if(!InvestigationPolicy.CanContinue(state,Now) ||
                            state.PendingTrigger!=(review.Turn.DiagnosticTriggerId??review.Turn.TriggerMessageId) ||
                            state.Stage is not (InvestigationStage.Ready or InvestigationStage.AwaitingReview))
                            throw new HubAccessException(409,"Revisione non più associata al turno atteso.");
                        state.Rounds++;
                        state.Stage=InvestigationStage.Running;
                        state.ActiveOperationId=input.ReviewId;
                        state.Reason="";
                    },c.RequestAborted);
                }
                review.Turn.EvidenceText=input.EvidenceText;review.Turn.UserText=input.UserText;review.Turn.Approved=true;review.Turn.ImagesReviewed=true;
                sessions.Require(device,caseId);var work=Generate(review.Turn,device,input.ReviewId,lifetime!.Token);tasks[input.ReviewId]=work;
                _=work.ContinueWith(_=>{tasks.TryRemove(input.ReviewId,out var ignored);},TaskScheduler.Default);
                return Results.Accepted(value:new{OperationId=input.ReviewId});
                }finally{commands.Release();}
            });
            web.MapPost("/api/cases/{caseId:guid}/ai/cancel",(Guid caseId,HttpContext c)=>{sessions.Require(Device(c),caseId);engine.CancelCase(caseId);return Results.NoContent();});
            web.MapGet("/api/events",async(HttpContext c)=>
            {
                if(!Guid.TryParse(c.Request.Query["caseId"],out var caseId))throw new HubAccessException(400,"Selezionare una lavorazione.");
                var device=Device(c);await Case(device,caseId,c.RequestAborted);
                using var cancel=CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted,device.Cancellation,lifetime!.Token);
                var subscription=events.Subscribe(caseId);c.Response.ContentType="text/event-stream";c.Response.Headers["X-Accel-Buffering"]="no";
                try
                {
                    await Send(new("ready",caseId));
                    while(!cancel.IsCancellationRequested)
                    {
                        using var poll=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);poll.CancelAfter(TimeSpan.FromSeconds(10));
                        try{var value=await subscription.Reader.ReadAsync(poll.Token);sessions.Require(device,caseId);await Send(value);}
                        catch(OperationCanceledException) when(!cancel.IsCancellationRequested){sessions.Require(device,caseId);await c.Response.WriteAsync(": heartbeat\n\n",cancel.Token);await c.Response.Body.FlushAsync(cancel.Token);}
                    }
                }
                catch(OperationCanceledException){}
                finally
                {
                    events.Unsubscribe(subscription.Id);
                    await PauseDisconnectedInvestigation(device);
                    if(!((CancellationToken)c.Items["transportCancellation"]!).IsCancellationRequested&&!sessions.Authorized(device,caseId))try{await c.Response.WriteAsync("event: revoked\ndata: {}\n\n",CancellationToken.None);await c.Response.Body.FlushAsync(CancellationToken.None);}catch(IOException){}
                }
                async Task Send(HubEvent value){sessions.Require(device,caseId);await c.Response.WriteAsync("data: "+JsonSerializer.Serialize(value,Json)+"\n\n",cancel.Token);await c.Response.Body.FlushAsync(cancel.Token);}
            });
            MapDiagnostics(web);
            MapDeviceReferenceRoutes(web);
            MapInvestigations(web);
            engine.Progressed+=OnProgress;
            try{await web.StartAsync(token).ConfigureAwait(false);}catch{engine.Progressed-=OnProgress;await web.DisposeAsync();throw;}
            app=web;Endpoint=origin;Status=options.EnableLan?"LAN HTTPS attiva; verificare fiducia e DNS su ogni client.":options.EnableLoopbackHttps?"HTTPS locale attivo; accessibile solo da questo PC.":"Solo loopback HTTP di sviluppo; non raggiungibile da altri dispositivi.";Changed?.Invoke();
        }
        catch
        {
            certificate?.Dispose();certificate=null;lifetime?.Dispose();lifetime=null;Endpoint="";Status="Avvio non riuscito: controllare indirizzo, certificato, DNS e porta occupata.";Changed?.Invoke();throw;
        }
        finally{IsTransitioning=false;lifecycle.Release();}
    }
    private void OnProgress(AiProgress progress)=>events.Publish(new("progress",progress.CaseId,Progress:progress));
    private async Task Generate(PreparedTurn turn,DeviceSession session,Guid operation,CancellationToken stopping)
    {
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(stopping,session.Cancellation);
        AiResult? investigationResult=null;
        if(turn.InvestigationExpiresAtUtc is { } expiry)
        {
            var remaining=expiry-Now;
            cancel.CancelAfter(remaining>TimeSpan.Zero?remaining:TimeSpan.Zero);
        }
        try
        {
            var result=await engine.GenerateAsync(turn,null,cancel.Token);investigationResult=result;PublishDiagnosticProposal(turn,session,result);events.Publish(new("status",turn.CaseId,Progress:new(turn.CaseId,operation,"",result.Notice.Length>0?result.Notice:result.Status==AiRunStatus.Completed?"Risposta AI salvata.":"Richiesta non completata. Riprova AI avvia un nuovo tentativo esplicito.")));
        }
        catch(ProviderException ex){events.Publish(new("status",turn.CaseId,Progress:new(turn.CaseId,operation,"",ex.Message)));}
        catch{events.Publish(new("status",turn.CaseId,Progress:new(turn.CaseId,operation,"","Richiesta interrotta o non disponibile; messaggio locale conservato.")));}
        finally
        {
            try { await FinishInvestigation(turn,session,operation,investigationResult); }
            finally { events.Publish(new("changed",turn.CaseId)); }
        }
    }
    public async Task StopAsync(CancellationToken token=default)
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            IsTransitioning=true;
            if(app is null)return;var web=app;app=null;
            sessions.Clear();reviews.Clear();diagnosticPermits.Clear();lifetime!.Cancel();
            try{await Task.WhenAll(tasks.Values).WaitAsync(TimeSpan.FromSeconds(15),token).ConfigureAwait(false);}catch(TimeoutException){Status="Arresto in attesa del salvataggio AI.";throw;}
            finally{engine.Progressed-=OnProgress;await web.StopAsync(TimeSpan.FromSeconds(5));await web.DisposeAsync();certificate?.Dispose();certificate=null;lifetime.Dispose();lifetime=null;Endpoint="";Changed?.Invoke();}
            Status="Fermo; sessioni e codici invalidati.";Changed?.Invoke();
        }
        finally{IsTransitioning=false;lifecycle.Release();}
    }
    private async Task<RepairCase> Case(DeviceSession session,Guid id,CancellationToken token){sessions.Require(session,id);var item=await repository.GetAsync(id,token)??throw new HubAccessException(404,"Lavorazione non disponibile.");sessions.Require(session,id);return item;}
    private static string PolicyNotice(AiSettings s)=>s.Provider=="OpenAI"
        ? "OpenAI API opzionale a consumo, separata da ChatGPT Plus; nessun tetto USD gestito da questo adapter."
        : $"{(s.FreeOnly?"SOLO GRATUITI":"A CONSUMO")} - tetti USD input/output per 1M token {(s.FreeOnly?0:s.MaxPromptPrice)} / {(s.FreeOnly?0:s.MaxCompletionPrice)}; richiesta {(s.FreeOnly?0:s.MaxRequestPrice)}; immagine {(s.FreeOnly?0:s.MaxImagePrice)}. Non sono un budget totale.";
    private static object AttachmentView(Attachment a)=>new{a.Id,a.OriginalName,a.MediaType,a.SizeBytes,a.CreatedAtUtc};
    private static DeviceSession Device(HttpContext c)=>(DeviceSession)c.Items["device"]!;
    private static object SessionView(DeviceSession s)=>new{s.Id,s.Name,s.Profile,s.CaseId,s.ExpiresAt,s.Approved,s.Csrf};
    private static bool Fixed(string a,string b)=>a.Length==b.Length&&CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a),System.Text.Encoding.UTF8.GetBytes(b));
    private static byte[] ReadAsset(string name){using var stream=typeof(HubServer).Assembly.GetManifestResourceStream("TechForge.Mobile.Web."+name)??throw new InvalidOperationException("Risorsa web assente.");using var result=new MemoryStream();stream.CopyTo(result);return result.ToArray();}
    private static Task Error(HttpContext c,int status,string message){if(c.Response.HasStarted)return Task.CompletedTask;c.Response.StatusCode=status;return c.Response.WriteAsJsonAsync(new{error=message});}
    public async ValueTask DisposeAsync()=>await StopAsync();
    public void Dispose()=>StopAsync().GetAwaiter().GetResult();
}
