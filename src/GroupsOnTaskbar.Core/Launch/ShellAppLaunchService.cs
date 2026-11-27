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

        return Launch(
            new WindowsTargetBinding(kind, targetPath!, null, null),
            CancellationToken.None);
    }

    public LaunchResult Launch(WindowsTargetBinding binding)
        => Launch(binding, CancellationToken.None);

    public Task<LaunchResult> LaunchAsync(
        WindowsTargetBinding binding,
        CancellationToken cancellationToken = default)
        => Task.FromResult(Launch(binding, cancellationToken));

    private LaunchResult Launch(
        WindowsTargetBinding binding,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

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
            cancellationToken.ThrowIfCancellationRequested();
            var receipt = shellExecutor.Execute(normalizedTargetPath);
            return MapReceipt(receipt);
        }
        catch (UnauthorizedAccessException)
        {
            return MapNativeError(5);
        }
        catch (Win32Exception exception)
        {
            return MapNativeError(exception.NativeErrorCode);
        }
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
                => ConfirmedLaunchResultOf(
                    LaunchStatus.Started,
                    receipt.ProcessId),
            ShellExecutionStatus.ActivatedExisting
                when receipt.ProcessId is null && receipt.NativeErrorCode is null
                => ConfirmedLaunchResultOf(
                    LaunchStatus.ActivatedExisting,
                    null),
            ShellExecutionStatus.AcceptedUnconfirmed
                when receipt.ProcessId is null && receipt.NativeErrorCode is null
                => new LaunchResult(LaunchStatus.AcceptedUnconfirmed),
            ShellExecutionStatus.Rejected when receipt.ProcessId is null
                => MapNativeError(receipt.NativeErrorCode),
            _ => LaunchResultOf(
                LaunchStatus.LaunchRejected,
                "Windows returned an invalid launch receipt.")
        };
    }

    private static LaunchResult MapNativeError(int? nativeErrorCode)
        => nativeErrorCode switch
        {
            5 => LaunchResultOf(
                LaunchStatus.AccessDenied,
                "Windows denied access to this shortcut.",
                nativeErrorCode),
            740 => LaunchResultOf(
                LaunchStatus.ElevationRequired,
                "Windows requires elevation to start this shortcut.",
                nativeErrorCode),
            _ => LaunchResultOf(
                LaunchStatus.LaunchRejected,
                "Windows could not start this shortcut.",
                nativeErrorCode)
        };

    private static LaunchResult LaunchResultOf(
        LaunchStatus status,
        string? userMessage,
        int? nativeErrorCode = null)
        => new(
            status,
            ProcessId: null,
            NativeErrorCode: status switch
            {
                LaunchStatus.AccessDenied => 5,
                LaunchStatus.ElevationRequired => 740,
                _ => nativeErrorCode
            },
            UserMessage: userMessage,
            ConfirmedAtUtc: null);

    private static LaunchResult ConfirmedLaunchResultOf(
        LaunchStatus status,
        int? processId)
        => new(
            status,
            ProcessId: processId,
            NativeErrorCode: null,
            UserMessage: null,
            ConfirmedAtUtc: DateTimeOffset.UtcNow);
}
