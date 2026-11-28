namespace GroupsOnTaskbar.Core.Paths;

public static class EntryFileNamePolicy
{
    public const int MaximumFileNameLength = 255;
    public const string ManagerFileName = "Taskbar Groups Manager.lnk";

    private const string FallbackGroupName = "Taskbar Group";
    private const string LinkExtension = ".lnk";
    private static readonly char[] InvalidFileNameCharacters =
        ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> ReservedWindowsDeviceNames =
        new(
            [
                "CON", "PRN", "AUX", "NUL",
                "CLOCK$", "CONIN$", "CONOUT$",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
                "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³"
            ],
            StringComparer.OrdinalIgnoreCase);

    public static string CreateFileName(Guid id, string displayName)
        => CreateFileName(id, displayName, []);

    public static string CreateFileName(
        Guid id,
        string displayName,
        IEnumerable<string> occupiedFileNames)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "The group ID must not be empty.",
                nameof(id));
        }

        ArgumentNullException.ThrowIfNull(occupiedFileNames);

        var occupied = occupiedFileNames.ToHashSet(
            StringComparer.OrdinalIgnoreCase);
        occupied.Add(ManagerFileName);
        var sanitizedName = SanitizeName(displayName);
        var shortFileName = BuildFileName(
            sanitizedName,
            id.ToString("N")[..8]);
        if (!occupied.Contains(shortFileName)
            && !IsManagerFileName(shortFileName))
        {
            return shortFileName;
        }

        var fullFileName = BuildFileName(
            sanitizedName,
            id.ToString("N"));
        if (occupied.Contains(fullFileName)
            || IsManagerFileName(fullFileName))
        {
            throw new InvalidOperationException(
                "A unique entry filename could not be created for the group.");
        }

        return fullFileName;
    }

    public static string ResolveStoredFileName(
        string existingFileName,
        string newDisplayName)
    {
        _ = newDisplayName;
        ArgumentException.ThrowIfNullOrWhiteSpace(existingFileName);
        return existingFileName;
    }

    public static bool IsValidFileName(string? entryFileName)
    {
        if (string.IsNullOrWhiteSpace(entryFileName)
            || entryFileName is "." or ".."
            || !entryFileName.EndsWith(
                LinkExtension,
                StringComparison.OrdinalIgnoreCase)
            || entryFileName.Length > MaximumFileNameLength
            || entryFileName[^1] is '.' or ' '
            || entryFileName.Any(char.IsControl)
            || entryFileName.IndexOfAny(InvalidFileNameCharacters) >= 0
            || HasReservedWindowsDeviceStem(entryFileName))
        {
            return false;
        }

        return true;
    }

    public static bool IsValidGroupFileName(string? entryFileName)
        => IsValidFileName(entryFileName)
            && !IsManagerFileName(entryFileName);

    public static bool IsManagerFileName(string? entryFileName)
        => string.Equals(
            entryFileName,
            ManagerFileName,
            StringComparison.OrdinalIgnoreCase);

    private static string SanitizeName(string? displayName)
    {
        var sanitized = new string(
            (displayName ?? string.Empty)
                .Trim()
                .Select(character =>
                    char.IsControl(character)
                    || InvalidFileNameCharacters.Contains(character)
                        ? '_'
                        : character)
                .ToArray())
            .TrimEnd(' ', '.');

        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return FallbackGroupName;
        }

        return HasReservedWindowsDeviceStem(sanitized)
            ? $"{FallbackGroupName}-{sanitized}"
            : sanitized;
    }

    private static string BuildFileName(string name, string id)
    {
        var suffix = $"-{id}{LinkExtension}";
        var maximumNameLength = MaximumFileNameLength - suffix.Length;
        var length = Math.Min(name.Length, maximumNameLength);
        if (length > 0
            && char.IsHighSurrogate(name[length - 1])
            && length < name.Length
            && char.IsLowSurrogate(name[length]))
        {
            length--;
        }

        var truncatedName = name[..length].TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(truncatedName))
        {
            truncatedName = FallbackGroupName;
        }

        return $"{truncatedName}{suffix}";
    }

    private static bool HasReservedWindowsDeviceStem(string fileName)
    {
        var stem = fileName.EndsWith(
            LinkExtension,
            StringComparison.OrdinalIgnoreCase)
            ? fileName[..^LinkExtension.Length]
            : fileName;
        var firstDotIndex = stem.IndexOf('.');
        if (firstDotIndex >= 0)
        {
            stem = stem[..firstDotIndex];
        }

        stem = stem.TrimEnd(' ', '.');
        return ReservedWindowsDeviceNames.Contains(stem);
    }
}
