namespace GroupsOnTaskbar.Core.Paths;

public static class WindowsTargetPathPolicy
{
    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;

        var separators = path.Replace('/', '\\');
        if (separators.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            separators = @"\\" + separators[@"\\?\UNC\".Length..];
        else if (separators.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            separators = separators[@"\\?\".Length..];

        if (!TryReadPrefix(separators, out var prefix, out var remainder)) return false;

        var segments = new List<string>();
        foreach (var rawSegment in remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawSegment == ".") continue;
            if (rawSegment == "..")
            {
                if (segments.Count == 0) return false;
                segments.RemoveAt(segments.Count - 1);
                continue;
            }
            if (rawSegment.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0) return false;
            segments.Add(rawSegment);
        }

        normalized = segments.Count == 0
            ? prefix
            : prefix.EndsWith('\\')
                ? prefix + string.Join('\\', segments)
                : prefix + @"\" + string.Join('\\', segments);
        return true;
    }

    public static bool AreEqual(string? left, string? right) =>
        TryNormalize(left, out var leftPath) && TryNormalize(right, out var rightPath)
        && StringComparer.OrdinalIgnoreCase.Equals(leftPath, rightPath);

    private static bool TryReadPrefix(string path, out string prefix, out string remainder)
    {
        prefix = string.Empty;
        remainder = string.Empty;
        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\')
        {
            prefix = path[..2] + @"\";
            remainder = path[3..];
            return true;
        }
        if (!path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        var uncSegments = path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (uncSegments.Length < 2) return false;
        prefix = $@"\\{uncSegments[0]}\{uncSegments[1]}\";
        remainder = string.Join('\\', uncSegments.Skip(2));
        return true;
    }
}
