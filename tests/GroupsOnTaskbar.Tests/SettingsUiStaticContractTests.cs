using System.Xml.Linq;

namespace GroupsOnTaskbar.Tests;

public sealed class SettingsUiStaticContractTests
{
    [Fact]
    public void Settings_lists_disable_selection_while_saving()
    {
        var document = XDocument.Load(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "SettingsWindow.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        Assert.All(
            ["GroupsListView", "ShortcutsListView"],
            listName =>
            {
                var list = Assert.Single(
                    document.Descendants(),
                    element =>
                        (string?)element.Attribute(x + "Name") == listName);

                Assert.Equal(
                    "{x:Bind ViewModel.CanSelectItems, Mode=OneWay}",
                    (string?)list.Attribute("IsEnabled"));
            });
    }

    [Theory]
    [InlineData("OnGroupsListViewSelectionChanged")]
    [InlineData("OnShortcutsListViewSelectionChanged")]
    public void Settings_selection_handlers_restore_rejected_selection(
        string handlerName)
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "SettingsWindow.xaml.cs"));
        var handler = GetMethodSource(source, $"private void {handlerName}");
        var savingCheck = handler.IndexOf(
            "if (ViewModel.IsInteractionLocked)",
            StringComparison.Ordinal);
        var selectionSync = handler.IndexOf(
            "SyncSelectionFromViewModel();",
            savingCheck + 1,
            StringComparison.Ordinal);

        Assert.True(savingCheck >= 0);
        Assert.True(selectionSync > savingCheck);
        Assert.Contains("return;", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_save_finally_resynchronizes_selection()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "SettingsWindow.xaml.cs"));
        var handler = GetMethodSource(
            source,
            "private async void OnSaveButtonClick");
        var finallyStart = handler.IndexOf(
            "finally",
            StringComparison.Ordinal);

        Assert.True(finallyStart >= 0);
        Assert.Contains(
            "SyncSelectionFromViewModel();",
            handler[finallyStart..],
            StringComparison.Ordinal);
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
