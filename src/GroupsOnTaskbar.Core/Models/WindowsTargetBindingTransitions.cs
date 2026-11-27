using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Models;

internal static class WindowsTargetBindingTransitions
{
    internal static WindowsTargetBinding Create(string targetPath)
    {
        var kind = ClassifyPath(targetPath, out var normalizedTargetPath);
        return Create(kind, normalizedTargetPath);
    }

    private static WindowsTargetBinding Create(
        WindowsTargetKind kind,
        string normalizedTargetPath)
    {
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
        var kind = ClassifyPath(targetPath, out var normalizedTargetPath);
        return WindowsTargetPathPolicy.AreEqual(existing.Path, normalizedTargetPath)
            ? existing
            : Create(kind, normalizedTargetPath);
    }

    internal static WindowsTargetKind ClassifyPath(
        string targetPath,
        out string normalizedTargetPath)
    {
        if (!WindowsTargetPathPolicy.TryNormalize(targetPath, out normalizedTargetPath))
        {
            throw new ArgumentException("The target path is required.", nameof(targetPath));
        }

        if (normalizedTargetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return WindowsTargetKind.ShellLink;
        }

        if (normalizedTargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return WindowsTargetKind.Executable;
        }

        throw new ArgumentException(
            "Only .exe and .lnk targets are supported.",
            nameof(targetPath));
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
