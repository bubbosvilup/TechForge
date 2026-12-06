using TechForge.Core;

namespace TechForge.AI;

public static class InvestigationPolicy
{
    public const string QuestionPrefix = "DOMANDA_TECNICO:";

    public static bool AsksTechnician(string response) =>
        response.Split('\n').Any(line => line.TrimStart().StartsWith(QuestionPrefix, StringComparison.Ordinal) &&
            line.Trim().Length > QuestionPrefix.Length);

    public static void Validate(InvestigationStart request)
    {
        if (!Enum.IsDefined(request.Mode) || request.Limits is not
            { Rounds: >= 1 and <= 8, Executions: >= 1 and <= 14, Minutes: >= 1 and <= 120,
              OutputBytes: >= 1024 and <= 192000, ReportedTokens: >= 256 and <= 100000 } ||
            request.Scope is null || request.Scope.Length > DiagnosticRegistry.Available.Count ||
            (request.Mode == InvestigationMode.Bounded) != (request.Scope.Length > 0) ||
            request.Scope.Select(DiagnosticRegistry.Require).Distinct().Count() != request.Scope.Length ||
            request.Scope.Any(operation => DiagnosticRegistry.Require(operation).IsManualOnly))
            throw new ArgumentException("Modalità, ambito o limiti dell'indagine non validi.");
    }

    public static bool CanContinue(DiagnosticInvestigation state, DateTimeOffset now) =>
        state.ExpiresAtUtc > now && state.Rounds < state.Limits.Rounds &&
        state.ReportedTokens <= state.Limits.ReportedTokens - 256;

    public static bool InScope(DiagnosticInvestigation state, IReadOnlyList<DiagnosticSelection> operations) =>
        state.Mode == InvestigationMode.Bounded && !state.ScopeRevoked && operations.Count > 0 &&
        operations.All(x => state.Scope.Any(x.Matches));

    public static void RequireOperations(DiagnosticInvestigation state, DiagnosticSelection[] operations,
        bool approved, DateTimeOffset now, string? repeatReason = null)
    {
        if (operations.Any(operation => DiagnosticRegistry.Require(operation).IsManualOnly) ||
            state.ExpiresAtUtc <= now || state.Stage is not (InvestigationStage.AwaitingOperations or InvestigationStage.Ready) ||
            state.Executions + operations.Length > state.Limits.Executions ||
            state.OutputBytes >= state.Limits.OutputBytes ||
            operations.Any(x => state.Executed.Contains(x.Id)) &&
                (!approved || repeatReason is not { Length: >= 5 and <= 240 } || string.IsNullOrWhiteSpace(repeatReason)) ||
            state.Mode == InvestigationMode.Manual && operations.Length != 1 ||
            !approved && (state.Stage != InvestigationStage.AwaitingOperations || !InScope(state, operations)))
            throw new InvalidOperationException("Indagine in pausa, limite raggiunto, lettura ripetuta o approvazione mancante.");
    }
}
