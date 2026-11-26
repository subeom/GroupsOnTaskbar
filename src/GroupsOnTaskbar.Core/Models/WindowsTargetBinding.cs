namespace GroupsOnTaskbar.Core.Models;

public enum WindowsTargetKind
{
    Executable,
    ShellLink,
    PackagedApplication
}

public sealed record WindowsTargetBinding(
    WindowsTargetKind Kind,
    string Path,
    string? LastVerifiedResolvedPath,
    string? AppUserModelId,
    string? PackageFamilyName = null);
