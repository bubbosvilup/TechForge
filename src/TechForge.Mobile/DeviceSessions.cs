using System.Collections.Concurrent;
using System.Security.Cryptography;
using TechForge.Core;
namespace TechForge.Mobile;

public enum DeviceProfile { Technician, Repair, ChatPhoto }
public sealed record PairingGrant(string Code,DateTimeOffset ExpiresAt,DeviceProfile Profile,Guid? CaseId,int RepairMinutes=240);
public sealed class DeviceSession
{
    public Guid Id { get; }=Guid.NewGuid();
    public required string Name { get; init; }
    public required string Address { get; init; }
    public required DeviceProfile Profile { get; init; }
    public Guid? CaseId { get; init; }
    internal bool IsWorkbench { get; init; }
    public required string Csrf { get; init; }
    public DateTimeOffset ExpiresAt { get; internal set; }
    public bool Approved { get; internal set; }
    internal int RepairMinutes { get; init; }
    public bool Revoked { get; internal set; }
    internal DiagnosticSelection[] AdvertisedDiagnostics { get; set; } = [];
    internal DiagnosticProposal? DiagnosticProposal { get; set; }
    internal CancellationTokenSource Lifetime { get; }=new();
    public CancellationToken Cancellation=>Lifetime.Token;
}
public sealed class HubAccessException(int status,string message):Exception(message){public int Status { get; }=status;}

/// <summary>Ephemeral Hub-only grants and hashed bearer cookies. Nothing survives server stop.</summary>
public sealed class DeviceSessions(TimeProvider? time=null) : IDisposable
{
    private readonly TimeProvider clock=time??TimeProvider.System;
    private readonly object gate=new();
    private readonly Dictionary<string,PairingGrant> grants=[];
    private readonly Dictionary<string,DeviceSession> sessions=[];
    public event Action? Changed;
    private DateTimeOffset Now=>clock.GetUtcNow();
    public PairingGrant CreateGrant(DeviceProfile profile,Guid? caseId,int repairMinutes=240)
    {
        if(repairMinutes is <30 or >480 || !Enum.IsDefined(profile)||profile==DeviceProfile.Repair&&(caseId is null||caseId==Guid.Empty))throw new ArgumentException("Selezionare la lavorazione per il dispositivo in riparazione.");
        lock(gate)
        {
            Prune();if(grants.Count>=16)throw new HubAccessException(429,"Troppi codici attivi. Attendere la scadenza.");
            // 80 random bits, human-readable hex. Not a reusable session credential.
            var code=Convert.ToHexString(RandomNumberGenerator.GetBytes(10));var grant=new PairingGrant(code,Now.AddMinutes(2),profile,profile==DeviceProfile.Repair?caseId:null,repairMinutes);grants.Add(Hash(code),grant);return grant;
        }
    }
    public (string Token,DeviceSession Session) Redeem(string code,string name,string address,bool repairOnly=false)
    {
        if(code is null||string.IsNullOrWhiteSpace(name)||name.Length is <1 or >80||name.Any(char.IsControl)||code.Length>64)throw new HubAccessException(400,"Nome dispositivo o codice non valido.");
        lock(gate)
        {
            Prune();if(!grants.TryGetValue(Hash(code.Replace("-","").Replace(" ","").ToUpperInvariant()),out var grant)||grant.ExpiresAt<=Now)throw new HubAccessException(403,"Codice non valido, gia usato o scaduto.");
            if(repairOnly&&grant.Profile!=DeviceProfile.Repair)throw new HubAccessException(403,"Workbench richiede un codice per una singola lavorazione.");
            if(sessions.Count>=64)throw new HubAccessException(429,"Limite dispositivi raggiunto.");
            grants.Remove(Hash(grant.Code));
            var token=RandomToken();var session=new DeviceSession{Name=name.Trim(),Address=address,Profile=grant.Profile,CaseId=grant.CaseId,IsWorkbench=repairOnly,RepairMinutes=grant.RepairMinutes,Csrf=RandomToken(),ExpiresAt=Now.AddMinutes(2)};
            session.Lifetime.CancelAfter(TimeSpan.FromMinutes(2));sessions.Add(Hash(token),session);Changed?.Invoke();return(token,session);
        }
    }
    public void Approve(Guid id)
    {
        lock(gate)
        {
            var session=sessions.Values.SingleOrDefault(s=>s.Id==id)??throw new ArgumentException("Dispositivo non trovato.");
            if(!Alive(session))throw new HubAccessException(403,"Richiesta scaduta o revocata.");
            if(session.Approved)return;
            session.Approved=true;session.ExpiresAt=Now.AddMinutes(session.Profile==DeviceProfile.Repair?session.RepairMinutes:240);session.Lifetime.CancelAfter(session.ExpiresAt-Now);Changed?.Invoke();
        }
    }
    public DeviceSession? Find(string? token,bool pending=false)
    {
        if(token is null||token.Length!=64)return null;
        lock(gate)return sessions.TryGetValue(Hash(token),out var s)&&Alive(s)&&(pending||s.Approved)?s:null;
    }
    public bool Authorized(DeviceSession s,Guid caseId)=>Alive(s)&&s.Approved&&(s.Profile is DeviceProfile.Technician or DeviceProfile.ChatPhoto||s.CaseId==caseId);
    public void RequireConversationAccess(DeviceSession s){if(!Alive(s)||!s.Approved||s.Profile is not (DeviceProfile.Technician or DeviceProfile.ChatPhoto))throw new HubAccessException(403,"Accesso alle conversazioni del laboratorio non autorizzato.");}
    public void Require(DeviceSession s,Guid caseId){if(!Authorized(s,caseId))throw new HubAccessException(403,"Sessione scaduta o lavorazione non autorizzata.");}
    public void RequireTechnician(DeviceSession s){if(!Alive(s)||!s.Approved||s.Profile!=DeviceProfile.Technician)throw new HubAccessException(403,"Operazione riservata al dispositivo tecnico autorizzato.");}
    public bool Alive(DeviceSession s)=>!s.Revoked&&!s.Cancellation.IsCancellationRequested&&s.ExpiresAt>Now;
    public IReadOnlyList<DeviceSession> List(){lock(gate){Prune();return sessions.Values.OrderByDescending(s=>s.ExpiresAt).ToArray();}}
    public void Revoke(Guid id)
    {
        lock(gate){foreach(var s in sessions.Values.Where(s=>s.Id==id)){s.Revoked=true;s.Lifetime.Cancel();}Changed?.Invoke();}
    }
    public void Clear(){lock(gate){grants.Clear();foreach(var s in sessions.Values){s.Revoked=true;s.Lifetime.Cancel();}sessions.Clear();Changed?.Invoke();}}
    private void Prune()
    {
        foreach(var k in grants.Where(p=>p.Value.ExpiresAt<=Now).Select(p=>p.Key).ToArray())grants.Remove(k);
        foreach(var k in sessions.Where(p=>!Alive(p.Value)).Select(p=>p.Key).ToArray()){sessions[k].Lifetime.Cancel();sessions.Remove(k);}
    }
    private static string RandomToken()=>Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    public void Dispose()=>Clear();
}
