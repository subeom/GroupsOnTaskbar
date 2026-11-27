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
        if (binding is null
            || !WindowsTargetPathPolicy.TryNormalize(
                binding.Path,
                out var normalizedTargetPath)
            || !ShortcutTargetValidator.IsPathCompatibleWithKind(
                binding.Kind,
                normalizedTargetPath))
        {
            return Unavailable(snapshot);
        }

        var processId = FindMatchingProcessId(
            snapshot,
            binding,
            normalizedTargetPath);
        if (processId is > 0)
        {
            return RunningConfirmed(snapshot, processId.Value);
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

    private static int? FindMatchingProcessId(
        ProcessSnapshot snapshot,
        WindowsTargetBinding binding,
        string normalizedTargetPath)
    {
        var candidates = new List<string>();

        if (WindowsTargetPathPolicy.TryNormalize(
            binding.LastVerifiedResolvedPath,
            out var normalizedResolvedPath))
        {
            candidates.Add(normalizedResolvedPath);
        }

        if (binding.Kind is WindowsTargetKind.Executable
            or WindowsTargetKind.PackagedApplication)
        {
            candidates.Add(normalizedTargetPath);
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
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
                    && StringComparer.OrdinalIgnoreCase.Equals(
                        candidate,
                        normalizedExecutablePath))
                {
                    return processId;
                }
            }
        }

        return null;
    }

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
