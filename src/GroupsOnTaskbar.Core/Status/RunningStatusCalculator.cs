using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Core.Status;

public static class RunningStatusCalculator
{
    private const string RunningAccessibilityText = "Running";
    private const string RecentlyStartedAccessibilityText = "Recently started";
    private const string NotRunningAccessibilityText = "Not running";
    private const string UnknownAccessibilityText = "Running status is unavailable";
    private const string UnavailableAccessibilityText = "Target unavailable";

    public static AppLiveStatus Calculate(
        AppShortcut target,
        ProcessSnapshot snapshot,
        int? expectedProcessId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (expectedProcessId is > 0
            && snapshot.RunningProcessIds.Contains(expectedProcessId.Value))
        {
            return RunningConfirmed(snapshot, expectedProcessId.Value);
        }

        var binding = target.PlatformBindings?.Windows;
        var executableCandidates = BuildExecutableCandidates(binding);
        var processId = FindMatchingProcessId(snapshot, executableCandidates);
        if (processId is > 0)
        {
            return RunningConfirmed(snapshot, processId.Value);
        }

        if (!IsTargetAvailable(binding))
        {
            return Unavailable(snapshot);
        }

        if (snapshot.HasIncompletePermissionAccess)
        {
            return Unknown(snapshot);
        }

        return expectedProcessId is > 0
            ? new AppLiveStatus(
                AppLiveStatusKind.RecentlyStarted,
                expectedProcessId,
                snapshot.CapturedAtUtc,
                RecentlyStartedAccessibilityText)
            : new AppLiveStatus(
                AppLiveStatusKind.NotRunning,
                null,
                snapshot.CapturedAtUtc,
                NotRunningAccessibilityText);
    }

    private static HashSet<string> BuildExecutableCandidates(
        WindowsTargetBinding? binding)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (binding is null)
        {
            return candidates;
        }

        if (WindowsTargetPathPolicy.TryNormalize(
            binding.LastVerifiedResolvedPath,
            out var normalizedResolvedPath)
            && normalizedResolvedPath.EndsWith(
                ".exe",
                StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(normalizedResolvedPath);
        }

        if (binding.Kind is WindowsTargetKind.Executable
            or WindowsTargetKind.PackagedApplication
            && WindowsTargetPathPolicy.TryNormalize(
                binding.Path,
                out var normalizedTargetPath)
            && normalizedTargetPath.EndsWith(
                ".exe",
                StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(normalizedTargetPath);
        }

        return candidates;
    }

    private static int? FindMatchingProcessId(
        ProcessSnapshot snapshot,
        IReadOnlySet<string> executableCandidates)
    {
        foreach (var processId in snapshot.RunningProcessIds
            .Where(static processId => processId > 0)
            .Order())
        {
            if (snapshot.ExecutablePathsByProcessId.TryGetValue(
                processId,
                out var executablePath)
                && WindowsTargetPathPolicy.TryNormalize(
                    executablePath,
                    out var normalizedExecutablePath)
                && executableCandidates.Contains(normalizedExecutablePath))
            {
                return processId;
            }
        }

        return null;
    }

    private static bool IsTargetAvailable(WindowsTargetBinding? binding)
        => binding is not null
            && WindowsTargetPathPolicy.TryNormalize(
                binding.Path,
                out var normalizedTargetPath)
            && ShortcutTargetValidator.IsPathCompatibleWithKind(
                binding.Kind,
                normalizedTargetPath);

    private static AppLiveStatus RunningConfirmed(
        ProcessSnapshot snapshot,
        int processId)
        => new(
            AppLiveStatusKind.RunningConfirmed,
            processId,
            snapshot.CapturedAtUtc,
            RunningAccessibilityText);

    private static AppLiveStatus Unknown(ProcessSnapshot snapshot)
        => new(
            AppLiveStatusKind.Unknown,
            null,
            snapshot.CapturedAtUtc,
            UnknownAccessibilityText);

    private static AppLiveStatus Unavailable(ProcessSnapshot snapshot)
        => new(
            AppLiveStatusKind.Unavailable,
            null,
            snapshot.CapturedAtUtc,
            UnavailableAccessibilityText);
}
