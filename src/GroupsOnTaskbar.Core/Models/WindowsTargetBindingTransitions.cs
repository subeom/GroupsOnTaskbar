using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Models;

internal static class WindowsTargetBindingTransitions
{
    internal static WindowsTargetBinding Create(string targetPath)
    {
        var kind = targetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? WindowsTargetKind.ShellLink
            : WindowsTargetKind.Executable;
        return new WindowsTargetBinding(
            kind,
            targetPath,
            kind == WindowsTargetKind.Executable ? targetPath : null,
            null);
    }

    internal static WindowsTargetBinding Transition(
        WindowsTargetBinding existing,
        string targetPath)
    {
        return WindowsTargetPathPolicy.AreEqual(existing.Path, targetPath)
            ? existing
            : Create(targetPath);
    }
}
