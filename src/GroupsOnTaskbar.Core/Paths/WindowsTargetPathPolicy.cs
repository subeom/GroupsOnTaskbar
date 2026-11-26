namespace GroupsOnTaskbar.Core.Paths;

public static class WindowsTargetPathPolicy
{
    private static readonly char[] InvalidComponentCharacters =
        ['<', '>', ':', '"', '\\', '/', '|', '?', '*'];

    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl)) return false;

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
                if (segments.Count > 0)
                    segments.RemoveAt(segments.Count - 1);
                continue;
            }
            if (!IsSafeComponent(rawSegment)) return false;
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

        var serverEnd = path.IndexOf('\\', 2);
        if (serverEnd < 0) return false;

        var server = path[2..serverEnd];
        var shareEnd = path.IndexOf('\\', serverEnd + 1);
        if (shareEnd < 0) shareEnd = path.Length;

        var share = path[(serverEnd + 1)..shareEnd];
        if (!IsSafeComponent(server) || !IsSafeComponent(share)) return false;

        prefix = $@"\\{server}\{share}\";
        remainder = shareEnd < path.Length ? path[(shareEnd + 1)..] : string.Empty;
        return true;
    }

    private static bool IsSafeComponent(string component) =>
        component.Length > 0
        && component != "."
        && component != ".."
        && component.IndexOfAny(InvalidComponentCharacters) < 0;
}
