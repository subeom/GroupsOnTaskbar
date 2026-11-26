using System.Collections.Generic;
using System.IO;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Validation;

public static class ShortcutTargetValidator
{
    public static bool IsSupportedExtension(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var extension = Path.GetExtension(path);
        return extension.Equals(".exe", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<ValidationIssue> ValidateForAdd(
        string path,
        IEnumerable<string> existingPaths,
        Func<string, bool> fileExists)
    {
        if (!WindowsTargetPathPolicy.TryNormalize(path, out var normalizedPath))
        {
            return [new ValidationIssue("targetPath", "The selected target must use an absolute path.")];
        }

        if (!IsSupportedExtension(normalizedPath))
        {
            return [new ValidationIssue("targetPath", "Only .exe and .lnk targets are supported.")];
        }

        if (!fileExists(normalizedPath))
        {
            return [new ValidationIssue("targetPath", "The selected target does not exist.")];
        }

        foreach (var existingPath in existingPaths)
        {
            if (WindowsTargetPathPolicy.AreEqual(existingPath, normalizedPath))
            {
                return [new ValidationIssue("targetPath", "The selected target is already in this group.")];
            }
        }

        return [];
    }
}
