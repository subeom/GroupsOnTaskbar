using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Core.Configuration;

public static class V1ConfigurationMigrator
{
    private const int MaximumEntryFileNameLength = 255;
    private static readonly char[] InvalidFileNameCharacters =
        ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly string[] ReservedWindowsDeviceStems =
    [
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "CLOCK$",
        "CONIN$",
        "CONOUT$",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "COM¹",
        "COM²",
        "COM³",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
        "LPT¹",
        "LPT²",
        "LPT³"
    ];

    public static LauncherConfiguration Migrate(
        LegacyLauncherConfiguration legacyConfiguration)
    {
        ArgumentNullException.ThrowIfNull(legacyConfiguration);

        if (legacyConfiguration.SchemaVersion != LegacyLauncherConfiguration.SchemaVersionOne)
        {
            throw InvalidLegacyConfiguration(
                "schemaVersion: The schema version is not version 1.");
        }

        if (legacyConfiguration.Groups is null)
        {
            throw InvalidLegacyConfiguration(
                "groups: At least an empty groups collection is required.");
        }

        var usedEntryFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var migratedGroups = new AppGroup[legacyConfiguration.Groups.Length];

        for (var groupIndex = 0; groupIndex < legacyConfiguration.Groups.Length; groupIndex++)
        {
            var group = legacyConfiguration.Groups[groupIndex]
                ?? throw InvalidLegacyConfiguration($"groups[{groupIndex}]: A group entry is required.");

            if (group.Shortcuts is null)
            {
                throw InvalidLegacyConfiguration(
                    $"groups[{groupIndex}].shortcuts: A shortcuts collection is required.");
            }

            if (group.Name is null)
            {
                throw InvalidLegacyConfiguration(
                    $"groups[{groupIndex}].name: The group name is required.");
            }

            var shortcuts = new AppShortcut[group.Shortcuts.Length];
            for (var shortcutIndex = 0; shortcutIndex < group.Shortcuts.Length; shortcutIndex++)
            {
                var shortcut = group.Shortcuts[shortcutIndex]
                    ?? throw InvalidLegacyConfiguration(
                        $"groups[{groupIndex}].shortcuts[{shortcutIndex}]: A shortcut entry is required.");
                var pathField =
                    $"groups[{groupIndex}].shortcuts[{shortcutIndex}].targetPath";

                if (shortcut.DisplayName is null)
                {
                    throw InvalidLegacyConfiguration(
                        $"groups[{groupIndex}].shortcuts[{shortcutIndex}].displayName: "
                        + "The shortcut name is required.");
                }

                if (!WindowsTargetPathPolicy.TryNormalize(
                        shortcut.TargetPath,
                        out var normalizedTargetPath))
                {
                    throw InvalidLegacyConfiguration(
                        $"{pathField}: The target must use an absolute Windows path.");
                }

                if (!normalizedTargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && !normalizedTargetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    throw InvalidLegacyConfiguration(
                        $"{pathField}: Only .exe and .lnk targets are supported.");
                }

                var isExecutable = normalizedTargetPath.EndsWith(
                    ".exe",
                    StringComparison.OrdinalIgnoreCase);
                var binding = new WindowsTargetBinding(
                    isExecutable ? WindowsTargetKind.Executable : WindowsTargetKind.ShellLink,
                    normalizedTargetPath,
                    isExecutable ? normalizedTargetPath : null,
                    null);

                shortcuts[shortcutIndex] = new AppShortcut(
                    shortcut.Id,
                    shortcut.DisplayName,
                    shortcut.SortOrder,
                    new TargetPlatformBindings(binding, null));
            }

            migratedGroups[groupIndex] = new AppGroup(
                group.Id,
                group.Name,
                group.SortOrder,
                CreateEntryFileName(group, usedEntryFileNames),
                shortcuts,
                GroupIconAppearance.Default);
        }

        var normalized = ConfigurationValidator.Normalize(
            new LauncherConfiguration(
                LauncherConfiguration.CurrentSchemaVersion,
                migratedGroups,
                LabelDisplayMode.HoverOrFocus,
                ShowAttentionBadge: true,
                [.. ParityFeatureRegistry.Current.Values]));
        var issues = ConfigurationValidator.Validate(normalized);
        if (issues.Count > 0)
        {
            throw InvalidLegacyConfiguration(
                string.Join(
                    "; ",
                    issues.Select(issue => $"{issue.Field}: {issue.Message}")));
        }

        return normalized;
    }

    private static string CreateEntryFileName(
        LegacyAppGroup group,
        ISet<string> usedEntryFileNames)
    {
        var sanitizedName = SanitizeName(group.Name);
        var shortGuid = group.Id.ToString("N")[..8];
        var entryFileName = BuildEntryFileName(sanitizedName, shortGuid);

        if (!usedEntryFileNames.Add(entryFileName))
        {
            entryFileName = BuildEntryFileName(sanitizedName, group.Id.ToString("N"));
            if (!usedEntryFileNames.Add(entryFileName))
            {
                throw InvalidLegacyConfiguration(
                    "groups: Migrated entry filenames must be unique.");
            }
        }

        return entryFileName;
    }

    private static string SanitizeName(string name)
    {
        if (name is null)
        {
            return "Taskbar Group";
        }

        var sanitized = new string(
            name.Trim()
                .Select(character =>
                    char.IsControl(character)
                    || InvalidFileNameCharacters.Contains(character)
                        ? '_'
                        : character)
                .ToArray())
            .TrimEnd(' ', '.');

        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return "Taskbar Group";
        }

        return HasReservedWindowsDeviceStem(sanitized)
            ? $"Taskbar Group-{sanitized}"
            : sanitized;
    }

    private static bool HasReservedWindowsDeviceStem(string name)
    {
        var firstDotIndex = name.IndexOf('.');
        var stem = firstDotIndex >= 0 ? name[..firstDotIndex] : name;
        stem = stem.TrimEnd(' ', '.');
        return ReservedWindowsDeviceStems.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    private static string BuildEntryFileName(string name, string id)
    {
        const string extension = ".lnk";
        var suffix = $"-{id}{extension}";
        var maximumNameLength = MaximumEntryFileNameLength - suffix.Length;
        var truncatedName = name.Length <= maximumNameLength
            ? name
            : name[..maximumNameLength].TrimEnd(' ', '.');

        if (string.IsNullOrWhiteSpace(truncatedName))
        {
            truncatedName = "Taskbar Group";
        }

        return $"{truncatedName}{suffix}";
    }

    private static ArgumentException InvalidLegacyConfiguration(string message)
        => new(
            $"The v1 configuration is invalid: {message}",
            "legacyConfiguration");
}
