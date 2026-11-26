using System.ComponentModel;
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
        if (!WindowsTargetPathPolicy.TryNormalize(targetPath, out var normalizedTargetPath)
            || !ShortcutTargetValidator.IsSupportedExtension(normalizedTargetPath))
        {
            return new(
                LaunchStatus.LaunchFailed,
                "This shortcut is not a supported .exe or .lnk target.");
        }

        if (!_fileExists(normalizedTargetPath))
        {
            return new(
                LaunchStatus.TargetMissing,
                "The shortcut target no longer exists.");
        }

        try
        {
            shellExecutor.Execute(normalizedTargetPath);
            return new(LaunchStatus.Started);
        }
        catch (UnauthorizedAccessException)
        {
            return new(
                LaunchStatus.AccessDenied,
                "Windows denied access to this shortcut.");
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 5)
        {
            return new(
                LaunchStatus.AccessDenied,
                "Windows denied access to this shortcut.");
        }
        catch (Win32Exception)
        {
            return new(
                LaunchStatus.LaunchFailed,
                "Windows could not start this shortcut.");
        }
    }
}
