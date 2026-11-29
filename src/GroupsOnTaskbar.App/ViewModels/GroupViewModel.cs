using System.Collections.ObjectModel;

using Microsoft.UI.Xaml;

namespace GroupsOnTaskbar.App.ViewModels;

public sealed class GroupViewModel : ObservableObject
{
    private bool _isSelected;

    public GroupViewModel(Guid id, string name, IEnumerable<ShortcutViewModel> shortcuts)
    {
        Id = id;
        Name = name;
        Shortcuts = new ObservableCollection<ShortcutViewModel>(shortcuts);
    }

    public Guid Id { get; }

    public string Name { get; }

    public ObservableCollection<ShortcutViewModel> Shortcuts { get; }

    public string AccessibleName => $"{Name} group";

    public string AccessibleHelpText => $"{Shortcuts.Count} apps";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(SelectionIndicatorVisibility));
            }
        }
    }

    public Visibility SelectionIndicatorVisibility =>
        IsSelected ? Visibility.Visible : Visibility.Collapsed;
}
