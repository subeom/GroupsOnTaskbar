using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;
using GroupsOnTaskbar.Core.Validation;

namespace GroupsOnTaskbar.Core.Configuration;

public static class V1ConfigurationMigrator
{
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

            string entryFileName;
            try
            {
                entryFileName = EntryFileNamePolicy.CreateFileName(
                    group.Id,
                    group.Name,
                    usedEntryFileNames);
            }
            catch (ArgumentException)
            {
                throw InvalidLegacyConfiguration(
                    $"groups[{groupIndex}].id: The group id is required.");
            }
            catch (InvalidOperationException)
            {
                throw InvalidLegacyConfiguration(
                    "groups: Migrated entry filenames must be unique.");
            }

            usedEntryFileNames.Add(entryFileName);
            migratedGroups[groupIndex] = new AppGroup(
                group.Id,
                group.Name,
                group.SortOrder,
                entryFileName,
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

    private static ArgumentException InvalidLegacyConfiguration(string message)
        => new(
            $"The v1 configuration is invalid: {message}",
            "legacyConfiguration");
}
