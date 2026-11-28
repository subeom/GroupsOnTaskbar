using System.Xml.Linq;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class ManagerUiContractTests
{
    [Fact]
    public void Manager_UIA_contract_uses_repeaters_with_stable_item_names()
    {
        var xamlPath = RepositoryFile(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml");
        var document = XDocument.Load(xamlPath);
        var source = File.ReadAllText(xamlPath);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        Assert.DoesNotContain("<ListView", source, StringComparison.Ordinal);
        Assert.All(
            [
                "GroupsRepeater",
                "ShortcutsRepeater",
                "SelectedGroupHost",
                "StateBanner"
            ],
            expectedName =>
                Assert.Contains(
                    document.Descendants(),
                    element =>
                        (string?)element.Attribute(x + "Name")
                        == expectedName));
        Assert.All(
            [
                "ManagerGroupsRepeater",
                "ManagerSelectedGroupHost",
                "ManagerStateBanner",
                "ManagerShortcutsRepeater"
            ],
            expectedAutomationId =>
                Assert.Contains(
                    expectedAutomationId,
                    source,
                    StringComparison.Ordinal));
        Assert.Contains(
            "AutomationProperties.Name=\"{x:Bind Name}\"",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "AutomationProperties.Name=\"{x:Bind AccessibleName}\"",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_UIA_contract_assigns_items_and_supports_keyboard_save()
    {
        var source = File.ReadAllText(
            RepositoryFile(
                "src",
                "GroupsOnTaskbar.App",
                "ManagerWindow.xaml.cs"));
        var xaml = File.ReadAllText(
            RepositoryFile(
                "src",
                "GroupsOnTaskbar.App",
                "ManagerWindow.xaml"));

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
        Assert.Contains(
            "SaveKeyboardAccelerator",
            xaml,
            StringComparison.Ordinal);
        Assert.Contains(
            "EscapeKeyboardAccelerator",
            xaml,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_UIA_state_contract_has_exact_repair_and_target_actions()
    {
        var source = File.ReadAllText(
            RepositoryFile(
                "src",
                "GroupsOnTaskbar.App",
                "ViewModels",
                "ManagerViewModel.cs"));

        Assert.All(
            [
                "ManagerEmptyState",
                "ManagerSelectedGroupState",
                "ManagerMissingTargetState",
                "ManagerEntryRepairRequiredState",
                "ManagerRuntimeUnavailableState",
                "ManagerConfigCorruptState",
                "ManagerConfigUnreadableState",
                "ManagerUnsupportedSchemaState"
            ],
            automationId => Assert.Contains(
                automationId,
                source,
                StringComparison.Ordinal));
        Assert.All(
            [
                "ReselectTarget",
                "RemoveTarget",
                "PreviewFan",
                "RepairEntry",
                "OpenEntryFolder",
                "Exit"
            ],
            action => Assert.Contains(
                action,
                source,
                StringComparison.Ordinal));
    }

    private static string RepositoryFile(params string[] segments)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(
                Path.Combine(directory.FullName, "GroupsOnTaskbar.sln")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new DirectoryNotFoundException(
                "Repository root was not found.");
        }

        return Path.Combine([directory.FullName, .. segments]);
    }
}
