namespace GroupsOnTaskbar.Core.Presentation;

public sealed record LauncherPresentation
{
    public LauncherPresentation(
        IReadOnlyList<GroupPresentation> Groups,
        Guid? SelectedGroupId)
    {
        ArgumentNullException.ThrowIfNull(Groups);

        this.Groups = Array.AsReadOnly(Groups.ToArray());
        this.SelectedGroupId = SelectedGroupId;
    }

    public IReadOnlyList<GroupPresentation> Groups { get; }

    public Guid? SelectedGroupId { get; init; }

    public GroupPresentation? SelectedGroup => Groups.FirstOrDefault(group => group.Id == SelectedGroupId);

    public bool HasShortcuts => SelectedGroup?.Shortcuts.Count > 0;

    public void Deconstruct(
        out IReadOnlyList<GroupPresentation> Groups,
        out Guid? SelectedGroupId)
    {
        Groups = this.Groups;
        SelectedGroupId = this.SelectedGroupId;
    }
}

public sealed record GroupPresentation
{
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
        this.Shortcuts = Array.AsReadOnly(Shortcuts.ToArray());
    }

    public Guid Id { get; init; }

    public string Name { get; init; }

    public string EntryFileName { get; init; }

    public IReadOnlyList<ShortcutPresentation> Shortcuts { get; }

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

public sealed record ShortcutPresentation(
    Guid Id,
    string DisplayName,
    string TargetPath,
    bool IsAvailable);
