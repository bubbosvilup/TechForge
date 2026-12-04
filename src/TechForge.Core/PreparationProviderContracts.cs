namespace TechForge.Core;

// These transport-neutral contracts are exercised with fixtures. No production transport is registered.
public enum PreparationUpdateClass { Unknown, Security, Quality, Driver, Firmware, Feature, Preview }
public enum PreparationProviderState { Completed, Partial, Failed, Unavailable, Unknown, Cancelled }
public sealed record UpdateIdentity(Guid Id, int Revision);
public sealed record PreparationUpdate(UpdateIdentity Identity, PreparationUpdateClass Classification,
    bool Applicable, bool Optional, bool AgreementsAccepted);
public sealed record PreparationReadiness(bool PolicyAllows, bool NetworkAvailable, bool IsAdministrator,
    bool StorageCritical, bool StorageReviewed, long? FreeBytes, long RequiredBytes, bool RebootPending);
public sealed record PreparationProviderResult(PreparationProviderState State, bool RebootRequired);

public interface IPreparationWindowsUpdates
{
    Task<PreparationReadiness> ReadinessAsync(CancellationToken token);
    Task<IReadOnlyList<PreparationUpdate>> DiscoverAsync(CancellationToken token);
    Task<PreparationProviderResult> DownloadAsync(IReadOnlyList<UpdateIdentity> reviewed, CancellationToken token);
    Task<PreparationProviderResult> InstallAsync(IReadOnlyList<UpdateIdentity> reviewed, CancellationToken token);
    Task<bool> IsInstalledAsync(UpdateIdentity identity, CancellationToken token);
}

public sealed record PreparationPackageCandidate(string PackageId, string Source, string Publisher,
    string Version, bool MachineScope, bool HashVerified, bool SignatureVerified, bool AgreementsAccepted);

public interface IPreparationInstaller
{
    Task<PreparationProviderResult> InstallAsync(PreparationPackageCandidate package, CancellationToken token);
    Task<bool> VerifyRegistrationAsync(PreparationPackageCandidate package, CancellationToken token);
}

public static class PreparationProviderPolicy
{
    public static bool IsReady(PreparationReadiness state) => state.PolicyAllows && state.NetworkAvailable &&
        state.IsAdministrator && !state.StorageCritical && state.StorageReviewed && !state.RebootPending &&
        state.RequiredBytes > 0 && state.FreeBytes >= state.RequiredBytes;

    public static IReadOnlyList<UpdateIdentity> Eligible(IReadOnlyList<PreparationUpdate> discovered) =>
        discovered.GroupBy(item => item.Identity.Id).Where(group => group.Count() == 1)
            .Select(group => group.Single())
            .Where(item => item.Identity.Id != Guid.Empty && item.Identity.Revision > 0 && item.Applicable &&
                !item.Optional && item.AgreementsAccepted && item.Classification is PreparationUpdateClass.Security or PreparationUpdateClass.Quality)
            .Select(item => item.Identity).OrderBy(identity => identity.Id).Take(32).ToArray();

    public static bool SelectionMatches(IReadOnlyList<UpdateIdentity> reviewed, IReadOnlyList<PreparationUpdate> discovered)
    {
        var eligible = Eligible(discovered).ToHashSet();
        return reviewed.Count is >= 1 and <= 32 && reviewed.Distinct().Count() == reviewed.Count && reviewed.All(eligible.Contains);
    }

    public static bool CanStartAnotherCycle(int completedCycles, int limit, PreparationProviderResult result,
        bool independentlyVerified) =>
        limit is >= 1 and <= 3 && completedCycles is >= 1 && completedCycles < limit && independentlyVerified &&
        result.State == PreparationProviderState.Completed && !result.RebootRequired;

    public static bool PackageMatches(PreparationOperation definition, PreparationPackageCandidate candidate) =>
        definition.Kind == PreparationOperationKind.PackageInstall &&
        NewPcPreparation.Catalogue.Any(item => ReferenceEquals(item, definition)) &&
        candidate.PackageId == definition.PackageId && candidate.Source == definition.Source &&
        candidate.Publisher == definition.Publisher && candidate.MachineScope && candidate.HashVerified &&
        candidate.SignatureVerified && candidate.AgreementsAccepted && candidate.Version is { Length: >= 1 and <= 64 } &&
        candidate.Version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    public static bool ConfirmedInstallation(PreparationProviderResult result, bool registered) =>
        result.State == PreparationProviderState.Completed && !result.RebootRequired && registered;
}
