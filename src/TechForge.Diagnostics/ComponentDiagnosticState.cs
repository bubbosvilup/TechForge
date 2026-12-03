namespace TechForge.Diagnostics;

public enum ComponentExecutionState { Idle, Queued, Running, WaitingForAuthorization, Cancelled, Completed, Failed }
public enum ComponentFindingState { Unknown, ClearWithinScope, Attention, Critical }
public enum ComponentCoverage { NotTested, Partial, WithinDeclaredScope, Unsupported, Unavailable, Stale }

public sealed record ComponentDiagnosticObservation(ComponentIdentity Component, Guid ExecutionId,
    DateTimeOffset ObservedAt, ComponentCoverage Coverage, IReadOnlyList<StorageFinding> Findings);

public sealed record ComponentDiagnosticState(ComponentExecutionState Execution, ComponentFindingState Finding,
    ComponentCoverage Coverage, IReadOnlyList<ComponentDiagnosticObservation> History)
{
    public static ComponentDiagnosticState Project(ComponentIdentity component, ComponentExecutionState execution,
        IEnumerable<ComponentDiagnosticObservation> evidence)
    {
        var history = evidence.Where(entry => entry.Component == component).OrderBy(entry => entry.ObservedAt).ToArray();
        var coverage = history.LastOrDefault()?.Coverage ?? ComponentCoverage.NotTested;
        var findings = history.SelectMany(entry => entry.Findings).Select(finding => finding.Severity).ToHashSet();
        var health = findings.Contains(StorageHealth.Critical) ? ComponentFindingState.Critical :
            findings.Contains(StorageHealth.Attention) ? ComponentFindingState.Attention :
            coverage == ComponentCoverage.WithinDeclaredScope &&
                history[^1].Findings.Any(finding => finding.Severity == StorageHealth.Good)
                ? ComponentFindingState.ClearWithinScope : ComponentFindingState.Unknown;
        return new(execution, health, coverage, history);
    }
}
