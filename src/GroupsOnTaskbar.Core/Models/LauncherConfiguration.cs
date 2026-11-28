using System.Text.Json.Serialization;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Models;

[method: JsonConstructor]
public sealed record LauncherConfiguration(
    int SchemaVersion,
    AppGroup[] Groups,
    LabelDisplayMode LabelDisplayMode,
    bool ShowAttentionBadge,
    FeatureContractVersion[] FeatureContractVersions)
{
    public const int CurrentSchemaVersion = 2;

    public static LauncherConfiguration Empty { get; } = new(
        CurrentSchemaVersion,
        [],
        LabelDisplayMode.HoverOrFocus,
        true,
        []);

    public LauncherConfiguration(int SchemaVersion, AppGroup[] Groups)
        : this(
            SchemaVersion,
            Groups,
            LabelDisplayMode.HoverOrFocus,
            true,
            [])
    {
    }

    public bool Equals(LauncherConfiguration? other)
    {
        return other is not null
            && SchemaVersion == other.SchemaVersion
            && Groups.SequenceEqual(other.Groups)
            && LabelDisplayMode == other.LabelDisplayMode
            && ShowAttentionBadge == other.ShowAttentionBadge
            && FeatureContractVersions.SequenceEqual(other.FeatureContractVersions);
    }

    public override int GetHashCode()
    {
        var hashCode = new HashCode();
        hashCode.Add(SchemaVersion);
        foreach (var group in Groups)
        {
            hashCode.Add(group);
        }

        hashCode.Add(LabelDisplayMode);
        hashCode.Add(ShowAttentionBadge);
        foreach (var version in FeatureContractVersions)
        {
            hashCode.Add(version);
        }

        return hashCode.ToHashCode();
    }
}

[method: JsonConstructor]
public sealed record AppGroup(
    Guid Id,
    string Name,
    int SortOrder,
    string EntryFileName,
    AppShortcut[] Shortcuts,
    GroupIconAppearance Icon)
{
    public AppGroup(Guid Id, string Name, int SortOrder, AppShortcut[] Shortcuts)
        : this(
            Id,
            Name,
            SortOrder,
            EntryFileNamePolicy.CreateFileName(Id, Name),
            Shortcuts,
            GroupIconAppearance.Default)
    {
    }

    public bool Equals(AppGroup? other)
    {
        return other is not null
            && Id == other.Id
            && Name == other.Name
            && SortOrder == other.SortOrder
            && EntryFileName == other.EntryFileName
            && Shortcuts.SequenceEqual(other.Shortcuts)
            && Icon == other.Icon;
    }

    public override int GetHashCode()
    {
        var hashCode = new HashCode();
        hashCode.Add(Id);
        hashCode.Add(Name);
        hashCode.Add(SortOrder);
        hashCode.Add(EntryFileName);
        foreach (var shortcut in Shortcuts)
        {
            hashCode.Add(shortcut);
        }

        hashCode.Add(Icon);
        return hashCode.ToHashCode();
    }
}

[method: JsonConstructor]
public sealed record AppShortcut(
    Guid Id,
    string DisplayName,
    int SortOrder,
    TargetPlatformBindings PlatformBindings)
{
    public AppShortcut(Guid Id, string DisplayName, string TargetPath, int SortOrder)
        : this(
            Id,
            DisplayName,
            SortOrder,
            new TargetPlatformBindings(
                WindowsTargetBindingTransitions.Create(TargetPath),
                null))
    {
    }

    [JsonIgnore]
    public string TargetPath
    {
        get => PlatformBindings.Windows?.Path
            ?? PlatformBindings.MacOs?.BundlePath
            ?? string.Empty;
        init
        {
            if (PlatformBindings.Windows is not null)
            {
                var transitionedBinding =
                    WindowsTargetBindingTransitions.Transition(PlatformBindings.Windows, value);
                PlatformBindings = ReferenceEquals(transitionedBinding, PlatformBindings.Windows)
                    ? PlatformBindings
                    : PlatformBindings with
                    {
                        Windows = transitionedBinding
                    };
            }
            else if (PlatformBindings.MacOs is not null)
            {
                PlatformBindings = PlatformBindings with
                {
                    MacOs = PlatformBindings.MacOs with { BundlePath = value }
                };
            }
            else
            {
                PlatformBindings = new TargetPlatformBindings(
                    Windows: WindowsTargetBindingTransitions.Create(value),
                    MacOs: null);
            }
        }
    }
}

public sealed record TargetPlatformBindings(
    WindowsTargetBinding? Windows,
    MacOsTargetBinding? MacOs);

public sealed record GroupIconAppearance(string BackgroundPreset)
{
    public const string DefaultBackgroundPreset = "charcoal";

    public static GroupIconAppearance Default { get; } =
        new(DefaultBackgroundPreset);
}

public enum LabelDisplayMode
{
    HoverOrFocus,
    Always,
    Hidden
}
