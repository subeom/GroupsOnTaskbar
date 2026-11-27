using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Models;

internal static class WindowsTargetBindingTransitions
{
    internal static WindowsTargetBinding Create(string targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            throw new ArgumentException("The target path is required.", nameof(targetPath));
        }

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

    internal static WindowsTargetBinding NormalizeVerifiedResolvedPath(
        WindowsTargetBinding binding)
    {
        if (binding.LastVerifiedResolvedPath is null)
        {
            return binding;
        }

        return binding with
        {
            LastVerifiedResolvedPath =
                WindowsTargetPathPolicy.TryNormalize(
                    binding.LastVerifiedResolvedPath,
                    out var normalizedResolvedPath)
                    ? normalizedResolvedPath
                    : null
        };
    }
}
