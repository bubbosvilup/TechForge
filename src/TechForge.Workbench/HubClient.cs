using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using TechForge.Core;

namespace TechForge.Workbench;

internal sealed record SessionInfo(Guid Id, int Profile, Guid? CaseId, DateTimeOffset ExpiresAt, bool Approved, string Csrf);
internal sealed record CaseInfo(Guid Id, string Title, string Reference, long Revision, bool IsArchived,
    ChatMessage[] Messages, AttachmentInfo[] Attachments, bool Running, Guid? RetryTriggerId);
internal sealed record AttachmentInfo(Guid Id, string OriginalName, string MediaType);
internal sealed record ReviewInfo(Guid ReviewId, Guid CaseId, string Provider, string Model, string MemoryModel,
    string Instructions, string EvidenceText, string UserText, string Prices, Guid[] Images);
internal sealed record ConversationProgress(Guid CaseId, string Text, string Stage);
internal sealed record ConversationUpdate(string Type, Guid CaseId, ConversationProgress? Progress);
internal sealed class HubClientException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

internal sealed class HubClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient http;
    private SessionInfo? session;

    public HubClient(string endpoint, HttpMessageHandler? testTransport = null, HubConnectionProfile? profile = null)
    {
        var uri = HubConnectionProfile.ParseAuthority(endpoint);
        if (profile is not null && !string.Equals(profile.Authority, uri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("L'indirizzo non corrisponde al profilo Hub verificato.");
        var handler = testTransport ?? CreateHandler(profile);
        http = new HttpClient(handler) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Add("Origin", uri.GetLeftPart(UriPartial.Authority));
    }

    private static HttpMessageHandler CreateHandler(HubConnectionProfile? profile)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = true,
            CheckCertificateRevocationList = profile is not null
        };
        if (profile is not null)
            handler.ServerCertificateCustomValidationCallback = (request, certificate, _, errors) =>
                profile.Matches(request.RequestUri, certificate, errors, DateTimeOffset.UtcNow);
        return handler;
    }

    public string Authority => http.BaseAddress!.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
    private string CasePath => session is { Approved: true, Profile: 1, CaseId: { } id }
        ? $"/api/cases/{id}" : throw new InvalidOperationException("Sessione di riparazione non approvata.");

    public async Task<SessionInfo> PairAsync(string code, string name, CancellationToken token) =>
        Accept(await PostAsync<SessionInfo>("/api/pair", new { code, name, repairOnly = true }, token));

    public async Task<SessionInfo> SessionAsync(CancellationToken token) =>
        Accept(await GetAsync<SessionInfo>("/api/session", token));

    private SessionInfo Accept(SessionInfo info)
    {
        if (info.Profile != 1 || info.CaseId is null || info.CaseId == Guid.Empty ||
            session is not null && (session.Id != info.Id || session.CaseId != info.CaseId))
            throw new InvalidDataException("Hub ha restituito una sessione inattesa.");
        session = info;
        return info;
    }

    public async Task<CaseInfo> CaseAsync(CancellationToken token)
    {
        var item = await GetAsync<CaseInfo>(CasePath, token);
        if (item.Id != session?.CaseId)
            throw new InvalidDataException("Lavorazione Hub inattesa.");
        return item;
    }

    public Task<ChatMessage> SendAsync(Guid submissionId, string text, CancellationToken token) =>
        PostAsync<ChatMessage>(CasePath + "/messages", new { submissionId, text }, token);

    public async Task<DeviceReferenceResult> SearchDevicesAsync(string text, CancellationToken token)
    {
        using var response = await SendRequestAsync("/api/device-catalog/search?text=" + Uri.EscapeDataString(text) + "&limit=20", null, token);
        return (await response.Content.ReadFromJsonAsync<DeviceReferenceResult>(cancellationToken: token))!;
    }

    public async Task<DeviceReferenceDetail> DeviceReferenceAsync(Guid id, CancellationToken token)
    {
        using var response = await SendRequestAsync("/api/device-catalog/devices/" + id.ToString("D"), null, token);
        return (await response.Content.ReadFromJsonAsync<DeviceReferenceDetail>(cancellationToken: token))!;
    }

    public async Task<ManufacturerDocumentResult> ReadManufacturerDocumentAsync(ManufacturerDocumentRequest request, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(130));
        using var response = await SendRequestAsync("/api/device-catalog/documentation", JsonContent.Create(request), deadline.Token);
        return (await response.Content.ReadFromJsonAsync<ManufacturerDocumentResult>(cancellationToken: deadline.Token))!;
    }

    public Task<ReviewInfo> PrepareAsync(Guid triggerId, Guid[] images, bool retry, CancellationToken token,
        Guid? investigationId = null) =>
        PostAsync<ReviewInfo>(CasePath + "/ai/prepare", new { triggerId, images, retry, investigationId }, token);

    public async Task ApproveAsync(ReviewInfo review, string evidenceText, string userText, bool imagesApproved,
        CancellationToken token)
    {
        if (review.CaseId != session?.CaseId)
            throw new InvalidOperationException("Revisione di un'altra lavorazione.");
        using var response = await SendRequestAsync(CasePath + "/ai/approve", JsonContent.Create(new
        {
            review.ReviewId, evidenceText, userText, imagesApproved
        }), token);
    }

    public async Task CancelAiAsync(CancellationToken token)
    {
        using var response = await SendRequestAsync(CasePath + "/ai/cancel", JsonContent.Create(new { }), token);
    }

    public async Task AdvertiseAsync(DiagnosticSelection[] available, CancellationToken token)
    {
        using var response = await SendRequestAsync(CasePath + "/diagnostics/capabilities", JsonContent.Create(available), token);
    }

    public async Task<DiagnosticProposal?> ProposalAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await SendRequestAsync(CasePath + "/diagnostics/proposal", null, deadline.Token);
        return response.StatusCode == HttpStatusCode.NoContent ? null :
            await response.Content.ReadFromJsonAsync<DiagnosticProposal>(cancellationToken: deadline.Token);
    }

    private string InvestigationPath => CasePath + "/diagnostics/investigation";

    public async Task<DiagnosticInvestigation?> InvestigationAsync(CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await SendRequestAsync(InvestigationPath, null, deadline.Token);
        return response.StatusCode == HttpStatusCode.NoContent ? null :
            await response.Content.ReadFromJsonAsync<DiagnosticInvestigation>(cancellationToken: deadline.Token);
    }

    public Task<DiagnosticInvestigation> StartInvestigationAsync(InvestigationStart request, CancellationToken token) =>
        PostAsync<DiagnosticInvestigation>(InvestigationPath, request, token);

    public Task<DiagnosticInvestigation> ChangeInvestigationAsync(string action, CancellationToken token) =>
        PostAsync<DiagnosticInvestigation>(InvestigationPath + "/" + action, new { }, token);

    public Task<DiagnosticInvestigation> AnswerInvestigationAsync(Guid messageId, CancellationToken token) =>
        PostAsync<DiagnosticInvestigation>(InvestigationPath + "/answer", new InvestigationAnswer(messageId), token);

    public async Task VerifyInvestigationPermitAsync(Guid permitId, CancellationToken token)
    {
        using var response = await SendRequestAsync(InvestigationPath + $"/permits/{permitId}/verify", JsonContent.Create(new { }), token);
    }

    public async Task ClaimDiagnosticPermitAsync(Guid permitId, CancellationToken token)
    {
        using var response = await SendRequestAsync(CasePath + $"/diagnostics/permits/{permitId}/claim", JsonContent.Create(new { }), token);
    }

    public Task<DiagnosticPermit[]> ApproveDiagnosticsAsync(DiagnosticSelection[] operations, Guid? proposalRunId,
        CancellationToken token, Guid? investigationId = null, bool locallyApproved = true, string? repeatReason = null) =>
        PostAsync<DiagnosticPermit[]>(CasePath + "/diagnostics/approve",
            new DiagnosticApproval(operations, locallyApproved, proposalRunId, investigationId, repeatReason), token);

    public Task<ChatMessage> SubmitDiagnosticAsync(DiagnosticSubmission result, CancellationToken token) =>
        PostAsync<ChatMessage>(CasePath + "/diagnostics/result", result, token);

    public async Task<byte[]> ImageAsync(Guid id, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await SendRequestAsync(CasePath + $"/attachments/{id}", null, deadline.Token);
        if (response.Content.Headers.ContentLength is not (>= 1 and <= 25 * 1024 * 1024) ||
            response.Content.Headers.ContentType?.MediaType is not ("image/png" or "image/jpeg"))
            throw new InvalidDataException("Dimensione o tipo immagine inatteso.");
        var bytes = new byte[(int)response.Content.Headers.ContentLength.Value];
        using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
        await stream.ReadExactlyAsync(bytes, deadline.Token);
        return bytes;
    }

    public async Task UploadAsync(Guid id, byte[] png, CancellationToken token)
    {
        using var body = new ByteArrayContent(png);
        body.Headers.ContentType = new("image/png");
        using var request = new HttpRequestMessage(HttpMethod.Post, CasePath + "/attachments") { Content = body };
        request.Headers.Add("X-Submission-Id", id.ToString());
        request.Headers.Add("X-File-Name", "screenshot.png");
        using var response = await SendAsync(request, token);
    }

    public async IAsyncEnumerable<ConversationUpdate> WatchAsync([EnumeratorCancellation] CancellationToken token)
    {
        var caseId = session?.CaseId;
        using var response = await SendRequestAsync($"/api/events?caseId={caseId}", null, token);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(token));
        while (true)
        {
            using var inactivity = CancellationTokenSource.CreateLinkedTokenSource(token);
            inactivity.CancelAfter(TimeSpan.FromSeconds(25));
            var line = await reader.ReadLineAsync(inactivity.Token);
            if (line is null)
                yield break;
            if (line == "event: revoked")
                throw new HubClientException(HttpStatusCode.Unauthorized, "Sessione revocata.");
            if (!line.StartsWith("data: ", StringComparison.Ordinal))
                continue;
            var update = JsonSerializer.Deserialize<ConversationUpdate>(line.AsSpan(6), Json);
            if (update is not null && update.CaseId == caseId && (update.Progress is null || update.Progress.CaseId == caseId))
                yield return update;
        }
    }

    public async Task DisconnectAsync(CancellationToken token)
    {
        try
        {
            if (session is not null)
                using (await SendRequestAsync("/api/disconnect", JsonContent.Create(new { }), token)) { }
        }
        finally { Dispose(); }
    }

    private Task<T> GetAsync<T>(string path, CancellationToken token) => ReadAsync<T>(path, null, token);
    private Task<T> PostAsync<T>(string path, object data, CancellationToken token) =>
        ReadAsync<T>(path, JsonContent.Create(data), token);

    private async Task<T> ReadAsync<T>(string path, HttpContent? body, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await SendRequestAsync(path, body, deadline.Token);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: deadline.Token)
            ?? throw new InvalidDataException("Risposta Hub vuota.");
    }

    private async Task<HttpResponseMessage> SendRequestAsync(string path, HttpContent? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, path) { Content = body };
        return await SendAsync(request, token);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (session is { } info && request.Method == HttpMethod.Post)
            request.Headers.Add("X-TechForge-CSRF", info.Csrf);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.IsSuccessStatusCode)
            return response;
        using (response)
        {
            throw new HubClientException(response.StatusCode, response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Sessione scaduta o revocata.",
                HttpStatusCode.Forbidden => "Codice, sessione o operazione non autorizzata.",
                HttpStatusCode.Conflict => "Operazione in conflitto con lo stato del Hub. Controllare il caso e il provider.",
                HttpStatusCode.TooManyRequests => "Limite del Hub raggiunto. Riprovare esplicitamente.",
                _ => $"Operazione Hub non riuscita (HTTP {(int)response.StatusCode})."
            });
        }
    }

    public void Dispose()
    {
        session = null;
        http.Dispose();
    }
}
