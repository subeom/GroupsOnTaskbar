using System.Xml.Linq;

namespace GroupsOnTaskbar.Tests;

public sealed class ManagerUiContractTests
{
    [Fact]
    public void Manager_repeaters_disable_selection_while_saving()
    {
        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml");
        Assert.True(File.Exists(path), "The Manager window XAML must exist.");
        var document = XDocument.Load(path);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        Assert.All(
            ["GroupsRepeater", "ShortcutsRepeater"],
            repeaterName =>
            {
                var repeater = Assert.Single(
                    document.Descendants(),
                    element =>
                        (string?)element.Attribute(x + "Name") == repeaterName);

                Assert.Equal(
                    "{x:Bind ViewModel.CanSelectItems, Mode=OneWay}",
                    (string?)repeater.Attribute("IsEnabled"));
            });
    }

    [Fact]
    public void Manager_updates_mutable_shortcut_availability_bindings()
    {
        var xaml = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml"));

        Assert.Contains(
            "AutomationProperties.Name=\"{x:Bind AccessibleName, Mode=OneWay}\"",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "Visibility=\"{x:Bind AvailabilityVisibility, Mode=OneWay}\"",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "Text=\"{x:Bind AvailabilityText, Mode=OneWay}\"",
            xaml,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_wraps_the_complete_layout_in_horizontal_and_vertical_scrolling()
    {
        var document = XDocument.Load(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var root = Assert.Single(
            document.Descendants(),
            element => (string?)element.Attribute(x + "Name")
                == "ManagerRoot");

        Assert.Equal("ScrollViewer", root.Name.LocalName);
        Assert.Equal(
            "Auto",
            (string?)root.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal(
            "Auto",
            (string?)root.Attribute("VerticalScrollBarVisibility"));
        Assert.Equal("900", (string?)Assert.Single(root.Elements()).Attribute("MinWidth"));
        Assert.Equal("700", (string?)Assert.Single(root.Elements()).Attribute("MinHeight"));
    }

    [Fact]
    public void Manager_initial_size_is_fitted_and_centered_in_work_area()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var configure = GetMethodSource(
            source,
            "private void ConfigureWindow");
        var displayArea = configure.IndexOf(
            "DisplayArea.GetFromWindowId(",
            StringComparison.Ordinal);
        var fit = configure.IndexOf(
            ".FitCenteredToWorkArea(",
            StringComparison.Ordinal);
        var moveAndResize = configure.IndexOf(
            "AppWindow.MoveAndResize(",
            StringComparison.Ordinal);

        Assert.True(displayArea >= 0 && fit > displayArea);
        Assert.True(moveAndResize > fit);
        Assert.All(
            [
                "presenter.IsResizable = true;",
                "presenter.IsMaximizable = true;",
                "presenter.IsMinimizable = true;"
            ],
            contract => Assert.Contains(
                contract,
                configure,
                StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("OnGroupButtonClick")]
    [InlineData("OnShortcutButtonClick")]
    public void Manager_selection_handlers_restore_rejected_selection(
        string handlerName)
    {
        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs");
        Assert.True(File.Exists(path), "The Manager window code-behind must exist.");
        var source = File.ReadAllText(path);
        var handler = GetMethodSource(source, $"private void {handlerName}");
        var savingCheck = handler.IndexOf(
            "if (ViewModel.IsInteractionLocked)",
            StringComparison.Ordinal);
        var selectionSync = handler.IndexOf(
            "SyncPresentationFromViewModel();",
            savingCheck + 1,
            StringComparison.Ordinal);

        Assert.True(savingCheck >= 0);
        Assert.True(selectionSync > savingCheck);
        Assert.Contains("return;", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_save_finally_resynchronizes_items()
    {
        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs");
        Assert.True(File.Exists(path), "The Manager window code-behind must exist.");
        var source = File.ReadAllText(path);
        var handler = GetMethodSource(
            source,
            "private async void OnSaveButtonClick");
        var finallyStart = handler.IndexOf(
            "finally",
            StringComparison.Ordinal);

        Assert.True(finallyStart >= 0);
        Assert.Contains(
            "SyncPresentationFromViewModel();",
            handler[finallyStart..],
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_window_assigns_repeaters_without_ListView()
    {
        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs");
        Assert.True(File.Exists(path), "The Manager window code-behind must exist.");
        var source = File.ReadAllText(path);

        Assert.Contains(
            "GroupsRepeater.ItemsSource = ViewModel.Groups;",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "ShortcutsRepeater.ItemsSource = ViewModel.Shortcuts;",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "SelectedGroupHost.Content = ViewModel.SelectedGroup;",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("ListView", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_save_close_bypasses_only_the_automatic_close_lock()
    {
        var windowSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var controllerSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Windows",
            "ManagerWindowController.cs"));
        var closeHelper = GetMethodSource(
            windowSource,
            "private void CloseWindowAfterSaveWhileLocked");
        var closingHandler = GetMethodSource(
            windowSource,
            "private void OnAppWindowClosing");
        var close = closeHelper.IndexOf(
            "Close();",
            StringComparison.Ordinal);
        var allowClose = closeHelper.IndexOf(
            "_allowCloseWhileInteractionLocked = true;",
            StringComparison.Ordinal);
        var restoreGuard = closeHelper.IndexOf(
            "_allowCloseWhileInteractionLocked = false;",
            close,
            StringComparison.Ordinal);

        Assert.Contains(
            "window.RequestCloseAfterSave();",
            controllerSource,
            StringComparison.Ordinal);
        Assert.True(allowClose >= 0 && close > allowClose);
        Assert.True(restoreGuard > close);
        Assert.Contains(
            "if (!_allowCloseWhileInteractionLocked",
            closingHandler,
            StringComparison.Ordinal);
        Assert.Contains(
            "&& (ViewModel.IsInteractionLocked || _isSaving))",
            closingHandler,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_preview_requires_saved_configuration_in_ui_and_handler()
    {
        var xaml = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml"));
        var windowSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var viewModelSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "ManagerViewModel.cs"));

        Assert.Contains(
            "AutomationProperties.AutomationId=\"ManagerPreviewFanToolbarButton\"",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "IsEnabled=\"{x:Bind ViewModel.CanPreviewFan, Mode=OneWay}\"",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "IsEnabled=\"{x:Bind IsEnabled}\"",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            """
            public bool CanPreviewFan =>
                    CanEditSettings
                    && SelectedGroup is not null
                    && !HasPendingChanges;
            """,
            viewModelSource,
            StringComparison.Ordinal);

        var previewMethod = GetMethodSource(
            windowSource,
            "private async Task<ManagerCommandResult> PreviewFanAsync");
        var guard = previewMethod.IndexOf(
            "if (!ViewModel.CanPreviewFan)",
            StringComparison.Ordinal);
        var handler = previewMethod.IndexOf(
            "PreviewFanHandlerAsync(",
            StringComparison.Ordinal);
        var committedSnapshot = previewMethod.IndexOf(
            "ViewModel.CommittedSnapshot",
            handler,
            StringComparison.Ordinal);
        Assert.Contains(
            "Save changes before previewing the fan.",
            previewMethod,
            StringComparison.Ordinal);
        Assert.True(
            guard >= 0
            && handler > guard
            && committedSnapshot > handler);
    }

    [Fact]
    public void Manager_save_helper_requires_a_caller_owned_apply_lock()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var method = GetMethodSource(
            source,
            "private async Task<ManagerCommandResult> SaveManagerAsync");
        var lockStart = method.IndexOf(
            "ViewModel.IsApplyingSavedConfiguration = true;",
            StringComparison.Ordinal);
        var save = method.IndexOf(
            "await ViewModel.SaveCommandAsync()",
            StringComparison.Ordinal);
        var saveTry = method.IndexOf(
            "try",
            StringComparison.Ordinal);
        var saveCatch = method.IndexOf(
            "catch (Exception",
            save,
            StringComparison.Ordinal);
        var apply = method.IndexOf(
            "await saveCompleted(",
            StringComparison.Ordinal);

        Assert.True(saveTry >= 0 && saveTry < save);
        Assert.True(saveCatch > save);
        Assert.True(apply > save);
        Assert.Equal(-1, lockStart);
        Assert.DoesNotContain(
            "ViewModel.IsApplyingSavedConfiguration = false;",
            method,
            StringComparison.Ordinal);
        Assert.Contains(
            "return ManagerCommandResult.Failed(",
            method,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("private async void OnSaveButtonClick")]
    [InlineData("private async void OnSaveKeyboardAcceleratorInvoked")]
    [InlineData("internal async Task<ManagerCommandResult> RepairEntriesAsync")]
    public void Manager_save_callers_keep_locks_until_after_close(
        string signature)
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml.cs"));
        var handler = GetMethodSource(source, signature);
        var savingLock = handler.IndexOf(
            "_isSaving = true;",
            StringComparison.Ordinal);
        var applyLock = handler.IndexOf(
            "ViewModel.IsApplyingSavedConfiguration = true;",
            StringComparison.Ordinal);
        var save = handler.IndexOf(
            "await SaveManagerAsync()",
            StringComparison.Ordinal);
        var close = handler.IndexOf(
            "CloseWindowAfterSaveWhileLocked();",
            StringComparison.Ordinal);
        var successfulCloseCondition = handler.IndexOf(
            "if (result?.Success == true && _closeAfterSave)",
            StringComparison.Ordinal);
        var closeRequestReset = handler.IndexOf(
            "_closeAfterSave = false;",
            Math.Max(close, 0),
            StringComparison.Ordinal);
        var savingUnlock = handler.IndexOf(
            "_isSaving = false;",
            Math.Max(close, 0),
            StringComparison.Ordinal);
        var applyUnlock = handler.IndexOf(
            "ViewModel.IsApplyingSavedConfiguration = false;",
            Math.Max(close, 0),
            StringComparison.Ordinal);
        var closeFinally = handler.IndexOf(
            "finally",
            Math.Max(close, 0),
            StringComparison.Ordinal);

        Assert.True(savingLock >= 0 && savingLock < save);
        Assert.True(applyLock > savingLock && applyLock < save);
        Assert.True(close > save);
        Assert.True(
            successfulCloseCondition >= 0
            && successfulCloseCondition < close);
        Assert.True(closeRequestReset > close);
        Assert.True(savingUnlock > closeRequestReset);
        Assert.True(applyUnlock > savingUnlock);
        Assert.True(closeFinally > close && closeFinally < savingUnlock);
    }

    private static string GetMethodSource(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method was not found: {signature}");

        var nextMethod = source.IndexOf(
            "\n    private ",
            start + signature.Length,
            StringComparison.Ordinal);
        return nextMethod >= 0
            ? source[start..nextMethod]
            : source[start..];
    }
}
