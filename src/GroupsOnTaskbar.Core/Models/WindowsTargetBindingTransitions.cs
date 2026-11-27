using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Models;

internal static class WindowsTargetBindingTransitions
{
    internal static WindowsTargetBinding Create(string targetPath)
    {
        var normalizedTargetPath = NormalizeTargetPath(targetPath);
        var kind = normalizedTargetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? WindowsTargetKind.ShellLink
            : WindowsTargetKind.Executable;
        return new WindowsTargetBinding(
            kind,
            normalizedTargetPath,
            kind == WindowsTargetKind.Executable ? normalizedTargetPath : null,
            null);
    }

    internal static WindowsTargetBinding Transition(
        WindowsTargetBinding existing,
        string targetPath)
    {
        var normalizedTargetPath = NormalizeTargetPath(targetPath);
        return WindowsTargetPathPolicy.AreEqual(existing.Path, normalizedTargetPath)
            ? existing
            : Create(normalizedTargetPath);
    }

    private static string NormalizeTargetPath(string targetPath)
    {
        if (!WindowsTargetPathPolicy.TryNormalize(targetPath, out var normalizedTargetPath))
        {
            throw new ArgumentException("The target path is required.", nameof(targetPath));
        }

        return normalizedTargetPath;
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
