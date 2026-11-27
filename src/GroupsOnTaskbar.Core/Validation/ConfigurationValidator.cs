using System.Collections.Generic;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Validation;

public static class ConfigurationValidator
{
    public const int MaximumGroupNameLength = 60;
    public const int MaximumShortcutNameLength = 100;
    private const int MaximumEntryFileNameLength = 255;
    private static readonly char[] InvalidEntryFileNameCharacters =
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

    public static IReadOnlyList<ValidationIssue> Validate(LauncherConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var issues = new List<ValidationIssue>();

        if (configuration.SchemaVersion != LauncherConfiguration.CurrentSchemaVersion)
        {
            issues.Add(new ValidationIssue("schemaVersion", "The schema version is not supported."));
        }

        if (!Enum.IsDefined(configuration.LabelDisplayMode))
        {
            issues.Add(new ValidationIssue(
                "labelDisplayMode",
                "The label display mode is not supported."));
        }

        if (configuration.Groups is null)
        {
            issues.Add(new ValidationIssue("groups", "At least an empty groups collection is required."));
        }
        else
        {
            var groupIds = new HashSet<Guid>();
            var targetIds = new HashSet<Guid>();
            var entryFileNames = new HashSet<string?>(StringComparer.OrdinalIgnoreCase);

            for (var groupIndex = 0; groupIndex < configuration.Groups.Length; groupIndex++)
            {
                var group = configuration.Groups[groupIndex];
                var groupField = $"groups[{groupIndex}]";

                if (group is null)
                {
                    issues.Add(new ValidationIssue(groupField, "A group entry is required."));
                    continue;
                }

                ValidateIdentity(issues, $"{groupField}.id", group.Id, groupIds, "group");
                ValidateName(
                    issues,
                    $"{groupField}.name",
                    group.Name,
                    MaximumGroupNameLength,
                    "group");

                if (group.SortOrder != groupIndex)
                {
                    issues.Add(new ValidationIssue(
                        $"{groupField}.sortOrder",
                        "Group sort orders must be dense starting at zero."));
                }

                ValidateEntryFileName(
                    issues,
                    $"{groupField}.entryFileName",
                    group.EntryFileName,
                    entryFileNames);

                if (group.Shortcuts is null)
                {
                    issues.Add(new ValidationIssue($"{groupField}.shortcuts", "A shortcuts collection is required."));
                    continue;
                }

                var normalizedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (var shortcutIndex = 0; shortcutIndex < group.Shortcuts.Length; shortcutIndex++)
                {
                    var shortcut = group.Shortcuts[shortcutIndex];
                    var shortcutField = $"{groupField}.shortcuts[{shortcutIndex}]";

                    if (shortcut is null)
                    {
                        issues.Add(new ValidationIssue(shortcutField, "A shortcut entry is required."));
                        continue;
                    }

                    ValidateIdentity(
                        issues,
                        $"{shortcutField}.id",
                        shortcut.Id,
                        targetIds,
                        "target");
                    ValidateName(
                        issues,
                        $"{shortcutField}.displayName",
                        shortcut.DisplayName,
                        MaximumShortcutNameLength,
                        "shortcut");

                    if (shortcut.SortOrder != shortcutIndex)
                    {
                        issues.Add(new ValidationIssue(
                            $"{shortcutField}.sortOrder",
                            "Target sort orders must be dense starting at zero."));
                    }

                    ValidatePlatformBindings(
                        issues,
                        shortcutField,
                        shortcut.PlatformBindings,
                        normalizedTargets);
                }
            }
        }

        ValidateFeatureContractVersions(issues, configuration.FeatureContractVersions);
        return issues;
    }

    public static LauncherConfiguration Normalize(LauncherConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var normalizedGroups = configuration.Groups
            .OrderBy(group => group.SortOrder)
            .ThenBy(group => group.Id)
            .Select((group, groupIndex) => group with
            {
                Name = group.Name.Trim(),
                SortOrder = groupIndex,
                Shortcuts = group.Shortcuts
                    .OrderBy(shortcut => shortcut.SortOrder)
                    .ThenBy(shortcut => shortcut.Id)
                    .Select((shortcut, shortcutIndex) => shortcut with
                    {
                        DisplayName = shortcut.DisplayName.Trim(),
                        SortOrder = shortcutIndex,
                        PlatformBindings = shortcut.PlatformBindings with
                        {
                            Windows = WindowsTargetBindingTransitions.NormalizeVerifiedResolvedPath(
                                shortcut.PlatformBindings.Windows!)
                        }
                    })
                    .ToArray()
            })
            .ToArray();

        var versionsById = ParityFeatureRegistry.Current.Values.ToDictionary(
            version => version.FeatureId,
            StringComparer.Ordinal);
        foreach (var existing in configuration.FeatureContractVersions)
        {
            versionsById[existing.FeatureId] = existing;
        }

        return configuration with
        {
            Groups = normalizedGroups,
            FeatureContractVersions = versionsById.Values
                .OrderBy(version => version.FeatureId, StringComparer.Ordinal)
                .ToArray()
        };
    }

    private static void ValidateIdentity(
        ICollection<ValidationIssue> issues,
        string field,
        Guid id,
        ISet<Guid> knownIds,
        string label)
    {
        if (id == Guid.Empty)
        {
            issues.Add(new ValidationIssue(field, $"The {label} id is required."));
        }
        else if (!knownIds.Add(id))
        {
            issues.Add(new ValidationIssue(field, $"The {label} id is duplicated."));
        }
    }

    private static void ValidateEntryFileName(
        ICollection<ValidationIssue> issues,
        string field,
        string? entryFileName,
        ISet<string?> knownEntryFileNames)
    {
        if (string.IsNullOrWhiteSpace(entryFileName)
            || entryFileName == "."
            || entryFileName == ".."
            || !entryFileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            || entryFileName.Length > MaximumEntryFileNameLength
            || entryFileName[^1] is '.' or ' '
            || entryFileName.IndexOfAny(InvalidEntryFileNameCharacters) >= 0
            || entryFileName.Any(char.IsControl)
            || HasReservedWindowsDeviceStem(entryFileName))
        {
            issues.Add(new ValidationIssue(
                field,
                "The entry filename must be a valid Windows .lnk filename component."));
        }

        if (!knownEntryFileNames.Add(entryFileName))
        {
            issues.Add(new ValidationIssue(
                field,
                "The entry filename is duplicated."));
        }
    }

    private static bool HasReservedWindowsDeviceStem(string entryFileName)
    {
        var stem = entryFileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? entryFileName[..^".lnk".Length]
            : entryFileName;
        var firstDotIndex = stem.IndexOf('.');
        if (firstDotIndex >= 0)
        {
            stem = stem[..firstDotIndex];
        }

        stem = stem.TrimEnd(' ', '.');
        return ReservedWindowsDeviceStems.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    private static void ValidatePlatformBindings(
        ICollection<ValidationIssue> issues,
        string shortcutField,
        TargetPlatformBindings? bindings,
        ISet<string> normalizedTargets)
    {
        var bindingsField = $"{shortcutField}.platformBindings";
        if (bindings is null || bindings.Windows is null || bindings.MacOs is not null)
        {
            issues.Add(new ValidationIssue(
                bindingsField,
                "A Windows-only platform binding is required for this build."));
        }

        if (bindings?.Windows is null)
        {
            return;
        }

        var binding = bindings.Windows;
        var windowsField = $"{bindingsField}.windows";
        var isSupportedPath = TryNormalizeSupportedTargetPath(binding.Path, out var normalizedPath);
        if (!isSupportedPath)
        {
            issues.Add(new ValidationIssue(
                $"{windowsField}.path",
                "The target must be an absolute .exe or .lnk path."));
        }
        else if (!normalizedTargets.Add(normalizedPath))
        {
            issues.Add(new ValidationIssue(
                $"{windowsField}.path",
                "The target already exists in this group."));
        }

        if (!Enum.IsDefined(binding.Kind))
        {
            issues.Add(new ValidationIssue(
                $"{windowsField}.kind",
                "The Windows target kind is not supported."));
        }
        else if (isSupportedPath
            && !ShortcutTargetValidator.IsPathCompatibleWithKind(binding.Kind, normalizedPath))
        {
            issues.Add(new ValidationIssue(
                $"{windowsField}.path",
                "The target path extension must match the Windows target kind."));
        }

        if (binding.LastVerifiedResolvedPath is not null
            && !WindowsTargetPathPolicy.TryNormalize(
                binding.LastVerifiedResolvedPath,
                out _))
        {
            issues.Add(new ValidationIssue(
                $"{windowsField}.lastVerifiedResolvedPath",
                "The verified resolved target must use an absolute Windows path."));
        }

        if (binding.Kind == WindowsTargetKind.PackagedApplication)
        {
            if (string.IsNullOrWhiteSpace(binding.AppUserModelId))
            {
                issues.Add(new ValidationIssue(
                    $"{windowsField}.appUserModelId",
                    "The application user model id is required for a packaged target."));
            }

            if (string.IsNullOrWhiteSpace(binding.PackageFamilyName))
            {
                issues.Add(new ValidationIssue(
                    $"{windowsField}.packageFamilyName",
                    "The package family name is required for a packaged target."));
            }
        }
    }

    private static void ValidateFeatureContractVersions(
        ICollection<ValidationIssue> issues,
        FeatureContractVersion[]? versions)
    {
        if (versions is null)
        {
            issues.Add(new ValidationIssue(
                "featureContractVersions",
                "A feature contract versions collection is required."));
            return;
        }

        var featureIds = new HashSet<string>(StringComparer.Ordinal);

        for (var versionIndex = 0; versionIndex < versions.Length; versionIndex++)
        {
            var version = versions[versionIndex];
            var versionField = $"featureContractVersions[{versionIndex}]";
            if (version is null)
            {
                issues.Add(new ValidationIssue(versionField, "A feature contract version is required."));
                continue;
            }

            if (string.IsNullOrWhiteSpace(version.FeatureId))
            {
                issues.Add(new ValidationIssue(
                    $"{versionField}.featureId",
                    "The feature id is required."));
            }
            else if (!featureIds.Add(version.FeatureId))
            {
                issues.Add(new ValidationIssue(
                    "featureContractVersions",
                    "Feature ids must be unique."));
            }

            if (version.Major < 0)
            {
                issues.Add(new ValidationIssue(
                    $"{versionField}.major",
                    "The feature major version cannot be negative."));
            }

            if (version.Minor < 0)
            {
                issues.Add(new ValidationIssue(
                    $"{versionField}.minor",
                    "The feature minor version cannot be negative."));
            }
        }
    }

    private static bool TryNormalizeSupportedTargetPath(string path, out string normalizedPath)
    {
        normalizedPath = string.Empty;

        return WindowsTargetPathPolicy.TryNormalize(path, out normalizedPath)
            && ShortcutTargetValidator.IsSupportedExtension(normalizedPath);
    }

    private static void ValidateName(
        ICollection<ValidationIssue> issues,
        string field,
        string value,
        int maximumLength,
        string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            issues.Add(new ValidationIssue(field, $"The {label} name is required."));
            return;
        }

        if (value.Trim().Length > maximumLength)
        {
            issues.Add(new ValidationIssue(field, $"The {label} name must be {maximumLength} characters or fewer."));
        }
    }
}
