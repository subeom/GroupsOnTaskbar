using System.ComponentModel;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Core.Launch;

public sealed class ShellAppLaunchService(
    IShellExecutor shellExecutor,
    Func<string, bool>? fileExists = null) : IAppLaunchService
{
    private readonly Func<string, bool> _fileExists = fileExists ?? File.Exists;

    public LaunchResult Launch(string targetPath)
    {
        var kind = targetPath?.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) == true
            ? WindowsTargetKind.ShellLink
            : WindowsTargetKind.Executable;

        return Launch(new WindowsTargetBinding(kind, targetPath!, null, null));
    }

    public LaunchResult Launch(WindowsTargetBinding binding)
    {
        if (binding is null
            || !WindowsTargetPathPolicy.TryNormalize(binding.Path, out var normalizedTargetPath)
            || !IsSupportedBinding(binding.Kind, normalizedTargetPath))
        {
            return LaunchResultOf(
                LaunchStatus.LaunchRejected,
                "This shortcut is not a supported .exe or .lnk target.");
        }

        if (!_fileExists(normalizedTargetPath))
        {
            return LaunchResultOf(
                LaunchStatus.TargetMissing,
                "The shortcut target no longer exists.");
        }

        try
        {
            var receipt = shellExecutor.Execute(normalizedTargetPath);
            return MapReceipt(receipt);
        }
        catch (UnauthorizedAccessException)
        {
            return LaunchResultOf(
                LaunchStatus.AccessDenied,
                "Windows denied access to this shortcut.",
                5);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 5)
        {
            return LaunchResultOf(
                LaunchStatus.AccessDenied,
                "Windows denied access to this shortcut.",
                exception.NativeErrorCode);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 740)
        {
            return LaunchResultOf(
                LaunchStatus.ElevationRequired,
                "Windows requires elevation to start this shortcut.",
                exception.NativeErrorCode);
        }
        catch (Win32Exception exception)
        {
            return LaunchResultOf(
                LaunchStatus.LaunchRejected,
                "Windows could not start this shortcut.",
                exception.NativeErrorCode);
        }
    }

    public Task<LaunchResult> LaunchAsync(
        WindowsTargetBinding binding,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Launch(binding));
    }

    private static bool IsSupportedBinding(
        WindowsTargetKind kind,
        string normalizedTargetPath)
        => kind switch
        {
            WindowsTargetKind.Executable
                => ShortcutTargetValidator.IsPathCompatibleWithKind(
                    kind,
                    normalizedTargetPath),
            WindowsTargetKind.ShellLink
                => ShortcutTargetValidator.IsPathCompatibleWithKind(
                    kind,
                    normalizedTargetPath),
            _ => false
        };

    private static LaunchResult MapReceipt(ShellExecutionReceipt? receipt)
    {
        if (receipt is null)
        {
            return LaunchResultOf(
                LaunchStatus.Unconfirmed,
                "Windows accepted the launch request, but its result could not be confirmed.");
        }

        return receipt.Status switch
        {
            ShellExecutionStatus.Started
                when receipt.ProcessId is > 0 && receipt.NativeErrorCode is null
                => new LaunchResult(
                    LaunchStatus.Started,
                    receipt.ProcessId,
                    null,
                    null,
                    DateTimeOffset.UtcNow),
            ShellExecutionStatus.ActivatedExisting
                when receipt.ProcessId is null && receipt.NativeErrorCode is null
                => new LaunchResult(
                    LaunchStatus.ActivatedExisting,
                    null,
                    null,
                    null,
                    DateTimeOffset.UtcNow),
            ShellExecutionStatus.AcceptedUnconfirmed
                when receipt.ProcessId is null && receipt.NativeErrorCode is null
                => new LaunchResult(LaunchStatus.AcceptedUnconfirmed),
            ShellExecutionStatus.Rejected when receipt.ProcessId is null
                => LaunchResultOf(
                    LaunchStatus.LaunchRejected,
                    "Windows could not start this shortcut.",
                    receipt.NativeErrorCode),
            _ => LaunchResultOf(
                LaunchStatus.LaunchRejected,
                "Windows returned an invalid launch receipt.")
        };
    }

    private static LaunchResult LaunchResultOf(
        LaunchStatus status,
        string? userMessage,
        int? nativeErrorCode = null)
        => new(
            status,
            ProcessId: null,
            NativeErrorCode: nativeErrorCode,
            UserMessage: userMessage,
            ConfirmedAtUtc: null);
}
