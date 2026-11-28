using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Core.Presentation;

public sealed record LauncherPresentation
{
    private IReadOnlyList<GroupPresentation> _groups = null!;

    public LauncherPresentation(
        IReadOnlyList<GroupPresentation> Groups,
        Guid? SelectedGroupId,
        Guid? MissingRequestedGroupId = null)
    {
        ArgumentNullException.ThrowIfNull(Groups);

        this.Groups = Groups;
        this.SelectedGroupId = SelectedGroupId;
        this.MissingRequestedGroupId = MissingRequestedGroupId;
    }

    public IReadOnlyList<GroupPresentation> Groups
    {
        get => _groups;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _groups = Array.AsReadOnly(value.ToArray());
        }
    }

    public Guid? SelectedGroupId { get; init; }

    public Guid? MissingRequestedGroupId { get; init; }

    public bool IsMissingRequestedGroup =>
        MissingRequestedGroupId is not null;

    public GroupPresentation? SelectedGroup => Groups.FirstOrDefault(group => group.Id == SelectedGroupId);

    public bool HasShortcuts => SelectedGroup?.Shortcuts.Count > 0;

    public bool Equals(LauncherPresentation? other)
    {
        return ReferenceEquals(this, other)
            || (other is not null
                && Groups.SequenceEqual(other.Groups)
                && SelectedGroupId == other.SelectedGroupId
                && MissingRequestedGroupId
                    == other.MissingRequestedGroupId);
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var group in Groups)
        {
            hash.Add(group);
        }

        hash.Add(SelectedGroupId);
        hash.Add(MissingRequestedGroupId);
        return hash.ToHashCode();
    }

    public void Deconstruct(
        out IReadOnlyList<GroupPresentation> Groups,
        out Guid? SelectedGroupId)
    {
        Groups = this.Groups;
        SelectedGroupId = this.SelectedGroupId;
    }

    public void Deconstruct(
        out IReadOnlyList<GroupPresentation> Groups,
        out Guid? SelectedGroupId,
        out Guid? MissingRequestedGroupId)
    {
        Groups = this.Groups;
        SelectedGroupId = this.SelectedGroupId;
        MissingRequestedGroupId = this.MissingRequestedGroupId;
    }
}

public sealed record GroupPresentation
{
    private IReadOnlyList<ShortcutPresentation> _shortcuts = null!;

    public GroupPresentation(
        Guid Id,
        string Name,
        IReadOnlyList<ShortcutPresentation> Shortcuts)
        : this(Id, Name, string.Empty, Shortcuts)
    {
    }

    public GroupPresentation(
        Guid Id,
        string Name,
        string EntryFileName,
        IReadOnlyList<ShortcutPresentation> Shortcuts)
    {
        ArgumentNullException.ThrowIfNull(Shortcuts);

        this.Id = Id;
        this.Name = Name;
        this.EntryFileName = EntryFileName;
        this.Shortcuts = Shortcuts;
    }

    public Guid Id { get; init; }

    public string Name { get; init; }

    public string EntryFileName { get; init; }

    public IReadOnlyList<ShortcutPresentation> Shortcuts
    {
        get => _shortcuts;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _shortcuts = Array.AsReadOnly(value.ToArray());
        }
    }

    public bool Equals(GroupPresentation? other)
    {
        return ReferenceEquals(this, other)
            || (other is not null
                && Id == other.Id
                && Name == other.Name
                && EntryFileName == other.EntryFileName
                && Shortcuts.SequenceEqual(other.Shortcuts));
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id);
        hash.Add(Name);
        hash.Add(EntryFileName);
        foreach (var shortcut in Shortcuts)
        {
            hash.Add(shortcut);
        }

        return hash.ToHashCode();
    }

    public void Deconstruct(
        out Guid Id,
        out string Name,
        out IReadOnlyList<ShortcutPresentation> Shortcuts)
    {
        Id = this.Id;
        Name = this.Name;
        Shortcuts = this.Shortcuts;
    }

    public void Deconstruct(
        out Guid Id,
        out string Name,
        out string EntryFileName,
        out IReadOnlyList<ShortcutPresentation> Shortcuts)
    {
        Id = this.Id;
        Name = this.Name;
        EntryFileName = this.EntryFileName;
        Shortcuts = this.Shortcuts;
    }
}

public sealed record ShortcutPresentation
{
    private WindowsTargetBinding _windowsBinding = null!;

    public ShortcutPresentation(
        Guid Id,
        string DisplayName,
        string TargetPath,
        bool IsAvailable)
        : this(
            Id,
            DisplayName,
            CreateWindowsBinding(TargetPath),
            IsAvailable)
    {
    }

    public ShortcutPresentation(
        Guid Id,
        string DisplayName,
        WindowsTargetBinding WindowsBinding,
        bool IsAvailable)
    {
        ArgumentNullException.ThrowIfNull(WindowsBinding);

        this.Id = Id;
        this.DisplayName = DisplayName;
        this._windowsBinding = WindowsBinding;
        this.IsAvailable = IsAvailable;
    }

    public Guid Id { get; init; }

    public string DisplayName { get; init; }

    public string TargetPath
    {
        get => _windowsBinding.Path;
        init => _windowsBinding = CreateWindowsBinding(value);
    }

    public bool IsAvailable { get; init; }

    public WindowsTargetBinding WindowsBinding => _windowsBinding;

    public void Deconstruct(
        out Guid Id,
        out string DisplayName,
        out string TargetPath,
        out bool IsAvailable)
    {
        Id = this.Id;
        DisplayName = this.DisplayName;
        TargetPath = this.TargetPath;
        IsAvailable = this.IsAvailable;
    }

    private static WindowsTargetBinding CreateWindowsBinding(string targetPath)
    {
        var kind = targetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? WindowsTargetKind.ShellLink
            : WindowsTargetKind.Executable;

        return new WindowsTargetBinding(kind, targetPath, null, null);
    }
}
