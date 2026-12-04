namespace TechForge.Core;

// Production adapters for these contracts remain unregistered. Provider observations must be revalidated at use.
public enum NotebookMedia { Unknown, Rotational, SolidState, VirtualOrShared }
public enum NotebookStorageSafety { Unknown, ReviewedWithinScope, Critical }
public enum NotebookVolumeAction { OnlineNtfsScan, MediaAwareOptimization }
public sealed record NotebookVolume(Guid Target, Guid Snapshot, Guid Volume, Guid Disk, string FileSystem,
    bool Local, bool Dedicated, NotebookMedia Media, bool TrimSupported, NotebookStorageSafety Safety, long? FreeBytes);

public static class NotebookVolumePolicy
{
    public static bool IsEligible(NotebookVolume approved, NotebookVolume current, NotebookVolumeAction operation, long requiredFreeBytes,
        bool elevated, bool explicitlyApproved) =>
        elevated && explicitlyApproved && approved == current && current.Target != Guid.Empty && current.Snapshot != Guid.Empty &&
        current.Volume != Guid.Empty && current.Disk != Guid.Empty && current.Local && current.Dedicated &&
        current.Safety == NotebookStorageSafety.ReviewedWithinScope &&
        requiredFreeBytes > 0 && current.FreeBytes >= requiredFreeBytes &&
        operation switch
        {
            NotebookVolumeAction.OnlineNtfsScan => current.FileSystem == "NTFS",
            NotebookVolumeAction.MediaAwareOptimization => current.Media == NotebookMedia.Rotational ||
                current.Media == NotebookMedia.SolidState && current.TrimSupported,
            _ => false
        };
}

public sealed record NotebookTemporaryFile(Guid Root, Guid File, string RelativePath, long AllocatedBytes,
    bool OwnedByTool, bool ReparsePointOrAncestor, bool Locked);

public static class NotebookCleanupPolicy
{
    // Accept only files tracked by the tool inside a separately reviewed temporary root.
    // Relative strings are evidence, not paths to pass to a destructive API.
    public static IReadOnlyList<NotebookTemporaryFile> Preview(Guid approvedRoot, IEnumerable<NotebookTemporaryFile> candidates)
    {
        var bounded = candidates.Take(513).ToArray();
        if (bounded.Length > 512) return [];
        return bounded.GroupBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).Select(group => group.Single())
            .GroupBy(file => file.File).Where(group => group.Count() == 1).Select(group => group.Single())
            .Where(file => Eligible(approvedRoot, file)).Take(128).ToArray();
    }

    public static bool IsSameEligibleFile(Guid approvedRoot, NotebookTemporaryFile reviewed, NotebookTemporaryFile observed) =>
        reviewed == observed && Eligible(approvedRoot, observed);

    public static long? VerifiedReclaimedBytes(NotebookTemporaryFile reviewed, bool exactDeletionReported, bool verifiedAbsent, long? allocationRecovered) =>
        exactDeletionReported && verifiedAbsent && allocationRecovered is >= 0 && allocationRecovered <= reviewed.AllocatedBytes
            ? allocationRecovered : null;

    private static bool Eligible(Guid root, NotebookTemporaryFile file) => root != Guid.Empty && file.Root == root &&
        file.File != Guid.Empty && file.OwnedByTool && !file.ReparsePointOrAncestor && !file.Locked &&
        file.AllocatedBytes >= 0 && file.RelativePath.Length is > 0 and <= 200 &&
        file.RelativePath.Split('/').All(IsSafeSegment);

    private static bool IsSafeSegment(string segment)
    {
        if (segment.Length == 0 || !char.IsAsciiLetterOrDigit(segment[0]) || segment.EndsWith('.') ||
            !segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')) return false;
        string stem = segment.Split('.')[0].ToUpperInvariant();
        return stem is not ("CON" or "NUL" or "PRN" or "AUX") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
              char.IsAsciiDigit(stem[3]));
    }
}

public enum NotebookStartupRole { Unknown, OrdinaryApplication, Windows, Security, Accessibility, Encryption, DeviceFunction }
public sealed record NotebookStartupObservation(Guid EntryId, string Label, string? Publisher, string Source, bool Enabled,
    bool IndependentlyVerified, NotebookStartupRole Role, TimeSpan? MeasuredImpact = null);

public enum NotebookPreference { Animation, Transition, PowerMode }
public sealed record NotebookPreferenceChange(Guid ProfileId, NotebookPreference Setting, string Before, string After);

public static class NotebookConfigurationPolicy
{
    public static bool EligibleForFutureStartupReview(NotebookStartupObservation entry) =>
        entry.EntryId != Guid.Empty && entry.Enabled && entry.IndependentlyVerified && entry.Role == NotebookStartupRole.OrdinaryApplication;

    public static bool CanReviewReversibleChange(Guid currentProfile, NotebookPreferenceChange change) =>
        currentProfile != Guid.Empty && currentProfile == change.ProfileId && change.Before != change.After &&
        (change.Setting switch
        {
            NotebookPreference.Animation or NotebookPreference.Transition =>
                change.Before is "On" or "Off" && change.After is "On" or "Off",
            NotebookPreference.PowerMode =>
                change.Before is "Balanced" or "BestEfficiency" && change.After is "Balanced" or "BestEfficiency",
            _ => false
        });
}
