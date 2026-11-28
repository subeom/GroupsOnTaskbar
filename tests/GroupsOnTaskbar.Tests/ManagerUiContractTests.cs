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
    public void Manager_close_is_requested_after_post_save_lock_is_released()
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
        var unlock = windowSource.IndexOf(
            "ViewModel.IsApplyingSavedConfiguration = false;",
            StringComparison.Ordinal);
        var closeAfterSave = windowSource.IndexOf(
            "CloseIfRequestedAfterSave();",
            unlock,
            StringComparison.Ordinal);

        Assert.Contains(
            "window.RequestCloseAfterSave();",
            controllerSource,
            StringComparison.Ordinal);
        Assert.True(unlock >= 0 && closeAfterSave > unlock);
        Assert.Contains(
            "|| ViewModel.IsInteractionLocked",
            windowSource[
                windowSource.IndexOf(
                    "private void CloseIfRequestedAfterSave",
                    StringComparison.Ordinal)..],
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
    public void Manager_save_lock_covers_save_and_apply_callback()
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
        var apply = method.IndexOf(
            "await saveCompleted(",
            StringComparison.Ordinal);
        var unlock = method.IndexOf(
            "ViewModel.IsApplyingSavedConfiguration = false;",
            StringComparison.Ordinal);

        Assert.True(lockStart >= 0);
        Assert.True(save > lockStart);
        Assert.True(apply > save);
        Assert.True(unlock > apply);
        Assert.Equal(
            -1,
            method.IndexOf(
                "ViewModel.IsApplyingSavedConfiguration = true;",
                lockStart + 1,
                StringComparison.Ordinal));
        Assert.Equal(
            -1,
            method.IndexOf(
                "ViewModel.IsApplyingSavedConfiguration = false;",
                unlock + 1,
                StringComparison.Ordinal));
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
