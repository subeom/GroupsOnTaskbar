using System.ComponentModel;
using System.Runtime.InteropServices;
using GroupsOnTaskbar.App.ViewModels;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace GroupsOnTaskbar_App;

public sealed partial class ManagerWindow : Window
{
    private const int LogicalWindowWidth = 1120;
    private const int LogicalWindowHeight = 780;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private bool _isSaving;
    private bool _closeAfterSave;
    private bool _allowCloseWhileInteractionLocked;

    public ManagerWindow(ManagerViewModel viewModel)
    {
        ViewModel = viewModel ?? throw new ArgumentNullException(
            nameof(viewModel));
        InitializeComponent();

        Title = "Taskbar Groups Manager";
        ConfigureWindow();

        ManagerRoot.Loaded += OnManagerRootLoaded;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public event EventHandler? CancelRequested;

    public event EventHandler? ExitRequested;

    public Func<ManagerSavedEventArgs, Task>? SaveCompletedAsync { get; set; }

    public Func<Guid, LauncherConfiguration, Task<ManagerCommandResult>>?
        PreviewFanHandlerAsync
    { get; set; }

    public Func<Task<ManagerCommandResult>>?
        RepairEntryHandlerAsync
    { get; set; }

    public Func<Task<ManagerCommandResult>>?
        OpenEntryFolderHandlerAsync
    { get; set; }

    public Func<Exception, Task>? ReportExceptionAsync { get; set; }

    public ManagerViewModel ViewModel { get; }

    internal async Task<ManagerCommandResult> RepairEntriesAsync()
    {
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return ManagerCommandResult.Failed(
                "Settings are saving; wait for the current save to finish.");
        }

        ManagerCommandResult? result = null;
        try
        {
            _isSaving = true;
            ViewModel.IsApplyingSavedConfiguration = true;
            result = await SaveManagerAsync();
            await HandleCommandResultAsync(result);
            return result;
        }
        finally
        {
            try
            {
                SyncPresentationFromViewModel();
                if (result?.Success == true && _closeAfterSave)
                {
                    CloseWindowAfterSaveWhileLocked();
                }
            }
            finally
            {
                _closeAfterSave = false;
                _isSaving = false;
                ViewModel.IsApplyingSavedConfiguration = false;
            }
        }
    }

    private void ConfigureWindow()
    {
        AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
        AppWindow.Closing += OnAppWindowClosing;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = true;
            presenter.IsMaximizable = true;
            presenter.IsMinimizable = true;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        var desiredWidth = (int)Math.Round(
            LogicalWindowWidth * scale,
            MidpointRounding.AwayFromZero);
        var desiredHeight = (int)Math.Round(
            LogicalWindowHeight * scale,
            MidpointRounding.AwayFromZero);
        var displayArea = DisplayArea.GetFromWindowId(
            AppWindow.Id,
            DisplayAreaFallback.Nearest);
        var placement = WindowPlacementCalculator
            .FitCenteredToWorkArea(
                ToScreenRect(displayArea.WorkArea),
                desiredWidth,
                desiredHeight);

        AppWindow.MoveAndResize(
            new RectInt32(
                placement.X,
                placement.Y,
                placement.Width,
                placement.Height));
    }

    private static ScreenRect ToScreenRect(RectInt32 rect)
        => new(rect.X, rect.Y, rect.Width, rect.Height);

    private void OnManagerRootLoaded(object sender, RoutedEventArgs e)
        => SyncPresentationFromViewModel();

    private void OnViewModelPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ManagerViewModel.SelectedGroup)
            or nameof(ManagerViewModel.SelectedShortcut)
            or nameof(ManagerViewModel.StateViewModel)
            or nameof(ManagerViewModel.LastEntryShortcutSyncResults)
            or nameof(ManagerViewModel.HasCommittedSave))
        {
            SyncPresentationFromViewModel();
        }
    }

    private void SyncPresentationFromViewModel()
    {
        GroupsRepeater.ItemsSource = ViewModel.Groups;
        ShortcutsRepeater.ItemsSource = ViewModel.Shortcuts;
        StateActionsRepeater.ItemsSource =
            ViewModel.StateViewModel.Actions
                .Select(action => action with
                {
                    IsEnabled = ViewModel.CanExecuteStateAction(
                        action.Action)
                })
                .ToArray();
        SelectedGroupHost.Content = ViewModel.SelectedGroup;
    }

    private void OnAppWindowClosing(
        AppWindow sender,
        AppWindowClosingEventArgs args)
    {
        if (!_allowCloseWhileInteractionLocked
            && (ViewModel.IsInteractionLocked || _isSaving))
        {
            args.Cancel = true;
        }
    }

    private async void OnErrorInfoBarCloseButtonClick(
        InfoBar sender,
        object args)
    {
        await HandleCommandResultAsync(
            ViewModel.ClearErrorMessage());
    }

    private void CommitPendingTextInput()
    {
        ViewModel.GroupNameInput = GroupNameTextBox.Text;
        ViewModel.ShortcutDisplayNameInput =
            ShortcutDisplayNameTextBox.Text;
    }

    private void OnGroupButtonClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsInteractionLocked)
        {
            SyncPresentationFromViewModel();
            return;
        }

        if (GetGroupItem(sender) is not { } group)
        {
            return;
        }

        ShowCommandResult(ViewModel.SelectGroup(group));
    }

    private void OnShortcutButtonClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsInteractionLocked)
        {
            SyncPresentationFromViewModel();
            return;
        }

        if (GetShortcutItem(sender) is not { } shortcut)
        {
            return;
        }

        ShowCommandResult(ViewModel.SelectShortcut(shortcut));
    }

    private void OnAddGroupButtonClick(object sender, RoutedEventArgs e)
    {
        CommitPendingTextInput();
        ShowCommandResult(ViewModel.AddGroup());
    }

    private void OnRenameGroupButtonClick(
        object sender,
        RoutedEventArgs e)
    {
        CommitPendingTextInput();
        ShowCommandResult(ViewModel.ApplyGroupName());
    }

    private async void OnDeleteGroupButtonClick(
        object sender,
        RoutedEventArgs e)
    {
        if (ViewModel.IsInteractionLocked
            || ViewModel.SelectedGroup is not { } group)
        {
            return;
        }

        try
        {
            var dialog = new ContentDialog
            {
                Title = $"Delete {group.Name}?",
                Content = new TextBlock
                {
                    Text =
                        "This removes the group and all of its app targets from the Manager. Saved Start entries are updated on the next save.",
                    TextWrapping = TextWrapping.WrapWholeWords
                },
                PrimaryButtonText = "Delete group",
                CloseButtonText = "Keep group",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = ManagerRoot.XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                ShowCommandResult(ViewModel.DeleteSelectedGroup());
            }
        }
        catch (Exception exception)
        {
            await ReportUnexpectedExceptionAsync(
                "The group deletion dialog could not be opened.",
                exception);
        }
    }

    private void OnMoveGroupUpButtonClick(
        object sender,
        RoutedEventArgs e)
        => ShowCommandResult(ViewModel.MoveSelectedGroup(-1));

    private void OnMoveGroupDownButtonClick(
        object sender,
        RoutedEventArgs e)
        => ShowCommandResult(ViewModel.MoveSelectedGroup(1));

    private async void OnAddShortcutButtonClick(
        object sender,
        RoutedEventArgs e)
    {
        try
        {
            var picker = CreateTargetPicker();
            var files = await picker.PickMultipleFilesAsync();
            foreach (var file in files)
            {
                ShowCommandResult(
                    ViewModel.AddShortcut(
                        Path.GetFileNameWithoutExtension(file.Path),
                        file.Path));
            }
        }
        catch (Exception exception)
        {
            await ReportUnexpectedExceptionAsync(
                "Apps could not be added.",
                exception);
        }
    }

    private void OnRenameShortcutButtonClick(
        object sender,
        RoutedEventArgs e)
    {
        CommitPendingTextInput();
        ShowCommandResult(ViewModel.ApplyShortcutName());
    }

    private async void OnReselectShortcutButtonClick(
        object sender,
        RoutedEventArgs e)
        => await PickAndReselectShortcutAsync();

    private void OnDeleteShortcutButtonClick(
        object sender,
        RoutedEventArgs e)
        => ShowCommandResult(ViewModel.DeleteSelectedShortcut());

    private void OnMoveShortcutUpButtonClick(
        object sender,
        RoutedEventArgs e)
        => ShowCommandResult(ViewModel.MoveSelectedShortcut(-1));

    private void OnMoveShortcutDownButtonClick(
        object sender,
        RoutedEventArgs e)
        => ShowCommandResult(ViewModel.MoveSelectedShortcut(1));

    private async void OnPreviewFanButtonClick(
        object sender,
        RoutedEventArgs e)
        => await HandleCommandResultAsync(
            await PreviewFanAsync());

    private async void OnRepairEntryButtonClick(
        object sender,
        RoutedEventArgs e)
        => await HandleCommandResultAsync(
            await RepairEntryAsync());

    private async void OnOpenEntryFolderButtonClick(
        object sender,
        RoutedEventArgs e)
        => await HandleCommandResultAsync(
            await OpenEntryFolderAsync());

    private async void OnStateActionButtonClick(
        object sender,
        RoutedEventArgs e)
    {
        if (GetStateAction(sender) is not { } action
            || !ViewModel.CanExecuteStateAction(action.Action))
        {
            return;
        }

        switch (action.Action)
        {
            case ManagerStateAction.AddGroup:
                GroupNameTextBox.Focus(FocusState.Programmatic);
                return;
            case ManagerStateAction.ReselectTarget:
                await HandleCommandResultAsync(
                    await PickAndReselectShortcutAsync());
                return;
            case ManagerStateAction.RemoveTarget:
                ShowCommandResult(ViewModel.DeleteSelectedShortcut());
                return;
            case ManagerStateAction.PreviewFan:
                await HandleCommandResultAsync(
                    await PreviewFanAsync());
                return;
            case ManagerStateAction.RepairEntry:
                await HandleCommandResultAsync(
                    await RepairEntryAsync());
                return;
            case ManagerStateAction.OpenEntryFolder:
                await HandleCommandResultAsync(
                    await OpenEntryFolderAsync());
                return;
            case ManagerStateAction.Exit:
                OnExitButtonClick(sender, e);
                return;
            default:
                ViewModel.SetErrorMessage(
                    "This Manager action is not available.");
                return;
        }
    }

    private async void OnSaveButtonClick(object sender, RoutedEventArgs e)
    {
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return;
        }

        ManagerCommandResult? result = null;
        try
        {
            _isSaving = true;
            ViewModel.IsApplyingSavedConfiguration = true;
            result = await SaveManagerAsync();
            await HandleCommandResultAsync(result);
        }
        catch (Exception exception)
        {
            await ReportUnexpectedExceptionAsync(
                "Settings could not be saved. Review the application log and try again.",
                exception);
        }
        finally
        {
            try
            {
                SyncPresentationFromViewModel();
                if (result?.Success == true && _closeAfterSave)
                {
                    CloseWindowAfterSaveWhileLocked();
                }
            }
            finally
            {
                _closeAfterSave = false;
                _isSaving = false;
                ViewModel.IsApplyingSavedConfiguration = false;
            }
        }
    }

    private async Task<ManagerCommandResult> SaveManagerAsync()
    {
        ManagerCommandResult result;
        try
        {
            result = await ViewModel.SaveCommandAsync();
        }
        catch (Exception exception)
        {
            if (!ViewModel.HasErrorMessage)
            {
                ViewModel.SetErrorMessage(
                    "Settings could not be saved. Review the application log and try again.");
            }

            return ManagerCommandResult.Failed(
                "Settings could not be saved. Review the error banner and try again.",
                exception);
        }

        if (!result.Success
            || ViewModel.LastSavedConfiguration
                is not { } savedConfiguration)
        {
            return result;
        }

        try
        {
            var saveCompleted = SaveCompletedAsync;
            if (saveCompleted is not null)
            {
                await saveCompleted(
                    new ManagerSavedEventArgs(savedConfiguration));
            }
        }
        catch (Exception exception)
        {
            ViewModel.SetErrorMessage(
                "Settings were saved, but the Manager could not apply them to the running app.");
            return ManagerCommandResult.Failed(
                "Settings were saved, but the running app could not apply them.",
                exception);
        }

        return result;
    }

    internal void RequestCloseAfterSave()
    {
        _closeAfterSave = true;
    }

    private async Task<ManagerCommandResult> PreviewFanAsync()
    {
        if (!ViewModel.CanPreviewFan)
        {
            return ManagerCommandResult.Failed(
                "Save changes before previewing the fan.");
        }

        if (ViewModel.SelectedGroup is not { } group)
        {
            return ManagerCommandResult.Failed(
                "Select a group before previewing its fan.");
        }

        if (PreviewFanHandlerAsync is null)
        {
            return ManagerCommandResult.Failed(
                "Fan preview is not available until the fan runtime is ready.");
        }

        try
        {
            return await PreviewFanHandlerAsync(
                group.Id,
                ViewModel.CommittedSnapshot);
        }
        catch (Exception exception)
        {
            return ManagerCommandResult.Failed(
                "The fan preview could not be opened.",
                exception);
        }
    }

    private async Task<ManagerCommandResult> RepairEntryAsync()
    {
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return ManagerCommandResult.Failed(
                "Settings are saving; wait for the current save to finish before repairing entries.");
        }

        if (RepairEntryHandlerAsync is null)
        {
            return ManagerCommandResult.Failed(
                "Start entry repair is not available in this Manager session.");
        }

        try
        {
            return await RepairEntryHandlerAsync();
        }
        catch (Exception exception)
        {
            return ManagerCommandResult.Failed(
                "The Start entry could not be repaired.",
                exception);
        }
    }

    private async Task<ManagerCommandResult> OpenEntryFolderAsync()
    {
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return ManagerCommandResult.Failed(
                "Settings are saving; wait for the current save to finish before opening the Start entry folder.");
        }

        if (OpenEntryFolderHandlerAsync is null)
        {
            return ManagerCommandResult.Failed(
                "The Start entry folder is not available in this Manager session.");
        }

        try
        {
            return await OpenEntryFolderHandlerAsync();
        }
        catch (Exception exception)
        {
            return ManagerCommandResult.Failed(
                "The Start entry folder could not be opened.",
                exception);
        }
    }

    private async Task<ManagerCommandResult>
        PickAndReselectShortcutAsync()
    {
        if (ViewModel.IsInteractionLocked
            || ViewModel.SelectedShortcut is null)
        {
            return ManagerCommandResult.Failed(
                "Select an app before reselecting its target.");
        }

        try
        {
            var picker = CreateTargetPicker();
            var file = await picker.PickSingleFileAsync();
            if (file is null)
            {
                return ManagerCommandResult.Succeeded(
                    "Target selection canceled.");
            }

            return ViewModel.ReselectSelectedShortcut(file.Path);
        }
        catch (Exception exception)
        {
            return ManagerCommandResult.Failed(
                "The target could not be selected.",
                exception);
        }
    }

    private FileOpenPicker CreateTargetPicker()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(
            picker,
            WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".exe");
        picker.FileTypeFilter.Add(".lnk");
        return picker;
    }

    private void OnCancelButtonClick(object sender, RoutedEventArgs e)
        => RequestCancel();

    private void OnExitButtonClick(object sender, RoutedEventArgs e)
    {
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return;
        }

        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void OnSaveKeyboardAcceleratorInvoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return;
        }

        ManagerCommandResult? result = null;
        try
        {
            _isSaving = true;
            ViewModel.IsApplyingSavedConfiguration = true;
            result = await SaveManagerAsync();
            await HandleCommandResultAsync(result);
        }
        finally
        {
            try
            {
                SyncPresentationFromViewModel();
                if (result?.Success == true && _closeAfterSave)
                {
                    CloseWindowAfterSaveWhileLocked();
                }
            }
            finally
            {
                _closeAfterSave = false;
                _isSaving = false;
                ViewModel.IsApplyingSavedConfiguration = false;
            }
        }
    }

    private void OnEscapeKeyboardAcceleratorInvoked(
        KeyboardAccelerator sender,
        KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        RequestCancel();
    }

    private void RequestCancel()
    {
        if (_isSaving || ViewModel.IsInteractionLocked)
        {
            return;
        }

        var result = ViewModel.Cancel();
        ShowCommandResult(result);
        if (result.Success)
        {
            CancelRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void CloseWindowAfterSaveWhileLocked()
    {
        _allowCloseWhileInteractionLocked = true;
        try
        {
            Close();
        }
        finally
        {
            _allowCloseWhileInteractionLocked = false;
        }
    }

    private void ShowCommandResult(ManagerCommandResult result)
    {
        if (result.Success)
        {
            return;
        }

        if (!ViewModel.HasErrorMessage)
        {
            ViewModel.SetErrorMessage(result.Message);
        }

        if (result.Exception is not null)
        {
            _ = ReportExceptionSafelyAsync(result.Exception);
        }
    }

    private async Task HandleCommandResultAsync(
        ManagerCommandResult result)
    {
        if (result.Success)
        {
            return;
        }

        if (!ViewModel.HasErrorMessage)
        {
            ViewModel.SetErrorMessage(result.Message);
        }

        if (result.Exception is not null)
        {
            await ReportExceptionSafelyAsync(result.Exception);
        }
    }

    private async Task ReportUnexpectedExceptionAsync(
        string safeMessage,
        Exception exception)
    {
        ViewModel.SetErrorMessage(safeMessage);
        await ReportExceptionSafelyAsync(exception);
    }

    private async Task ReportExceptionSafelyAsync(Exception exception)
    {
        var reportException = ReportExceptionAsync;
        if (reportException is null)
        {
            return;
        }

        try
        {
            await reportException(exception);
        }
        catch (Exception)
        {
        }
    }

    private ManagerGroupItemViewModel? GetGroupItem(object sender)
    {
        if (sender is not FrameworkElement element
            || element.Tag is not Guid id)
        {
            return null;
        }

        return ViewModel.Groups.FirstOrDefault(group => group.Id == id);
    }

    private ManagerShortcutItemViewModel? GetShortcutItem(object sender)
    {
        if (sender is not FrameworkElement element
            || element.Tag is not Guid id)
        {
            return null;
        }

        return ViewModel.Shortcuts.FirstOrDefault(
            shortcut => shortcut.Id == id);
    }

    private ManagerStateActionViewModel? GetStateAction(object sender)
    {
        if (sender is not FrameworkElement element
            || element.Tag is not ManagerStateAction action)
        {
            return null;
        }

        return ViewModel.StateViewModel.Actions.FirstOrDefault(
            stateAction => stateAction.Action == action);
    }
}

public sealed class ManagerSavedEventArgs(
    LauncherConfiguration configuration) : EventArgs
{
    public LauncherConfiguration Configuration { get; } =
        configuration;
}
