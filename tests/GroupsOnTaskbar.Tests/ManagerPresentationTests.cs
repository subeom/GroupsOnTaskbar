using System.Reflection;
using System.Xml.Linq;
using GroupsOnTaskbar.Core.Configuration;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Presentation;

namespace GroupsOnTaskbar.Tests;

public sealed class ManagerPresentationTests
{
    [Fact]
    public void Reordered_groups_are_visible_without_ListView_container_state()
    {
        var presentation = LauncherPresentationBuilder.Create(
            TestConfiguration.V2(
                TestConfiguration.Group(Guid.NewGuid(), "A", order: 2),
                TestConfiguration.Group(Guid.NewGuid(), "B", order: 0),
                TestConfiguration.Group(Guid.NewGuid(), "C", order: 1)),
            previousSelectedGroupId: null,
            fileExists: path => true);

        Assert.Equal(["B", "C", "A"], presentation.Groups.Select(group => group.Name));

        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml");
        Assert.True(File.Exists(path), "The Manager window XAML must exist.");

        var source = File.ReadAllText(path);
        Assert.DoesNotContain("<ListView", source, StringComparison.Ordinal);
        Assert.Contains("ItemsRepeater", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_failure_keeps_previous_snapshot()
    {
        var original = TestConfiguration.EmptyV2;
        var store = new FailingGroupStore(original);
        var session = new SettingsSession(original, store, _ => true);
        session.AddGroup("Work");

        await Assert.ThrowsAsync<IOException>(() => session.SaveAsync());

        Assert.Equal(
            original,
            GetConfigurationSnapshot(session, "OriginalSnapshot"));
        Assert.Equal(
            original,
            GetConfigurationSnapshot(session, "CommittedSnapshot"));
    }

    [Fact]
    public void Rebase_updates_committed_snapshot_without_replacing_original()
    {
        var original = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Original"));
        var store = new FailingGroupStore(original);
        var session = new SettingsSession(original, store, _ => true);
        session.AddGroup("Committed");
        var committed = session.Snapshot;

        session.Rebase(committed);

        Assert.Equal(
            original,
            GetConfigurationSnapshot(session, "OriginalSnapshot"));
        Assert.Equal(
            committed,
            GetConfigurationSnapshot(session, "CommittedSnapshot"));
        Assert.False(session.HasPendingChanges);
    }

    [Fact]
    public void Snapshot_properties_are_defensive_copies_of_editor_state()
    {
        var original = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Original"));
        var session = new SettingsSession(
            original,
            new FailingGroupStore(original),
            _ => true);

        var first = GetConfigurationSnapshot(session, "OriginalSnapshot");
        first.Groups[0] = first.Groups[0] with { Name = "Mutated" };

        Assert.Equal(
            "Original",
            Assert.Single(
                GetConfigurationSnapshot(session, "OriginalSnapshot").Groups).Name);
    }

    [Fact]
    public void Manager_markup_exposes_repeater_states_and_keyboard_actions()
    {
        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ManagerWindow.xaml");
        Assert.True(File.Exists(path), "The Manager window XAML must exist.");

        var document = XDocument.Load(path);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        Assert.All(
            ["ManagerGroupsRepeater", "ManagerSelectedGroupHost", "ManagerStateBanner"],
            automationId =>
                Assert.Contains(
                    document.Descendants(),
                    element => (string?)element.Attribute(
                        "AutomationProperties.AutomationId") == automationId));
        Assert.All(
            ["GroupsRepeater", "ShortcutsRepeater", "SelectedGroupHost", "StateBanner"],
            name => Assert.Contains(
                document.Descendants(),
                element => (string?)element.Attribute(x + "Name") == name));
        Assert.Equal(
            "Default",
            (string?)document.Root!.Attribute("RequestedTheme"));
        Assert.Contains("SaveKeyboardAccelerator", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("Escape", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_view_model_exposes_typed_commands_and_all_states()
    {
        var path = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "ViewModels",
            "ManagerViewModel.cs");
        Assert.True(File.Exists(path), "The Manager view model must exist.");
        var source = File.ReadAllText(path);

        Assert.Contains(
            "public sealed record ManagerCommandResult",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "public ManagerCommandResult AddGroup()",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "public ManagerCommandResult DeleteSelectedShortcut()",
            source,
            StringComparison.Ordinal);
        Assert.All(
            [
                "Empty",
                "SelectedGroup",
                "MissingTarget",
                "EntryRepairRequired",
                "RuntimeUnavailable",
                "ConfigCorrupt",
                "ConfigUnreadable",
                "UnsupportedSchema"
            ],
            state => Assert.Contains(state, source, StringComparison.Ordinal));
        Assert.Contains(
            "SetStartupLoadState(",
            source,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            string.Concat("Settings", "ViewModel"),
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_direct_save_checks_locked_state_before_saving()
    {
        var source = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "ViewModels",
                "ManagerViewModel.cs"));
        var saveStart = source.IndexOf(
            "public async Task<LauncherConfiguration> SaveAsync(",
            StringComparison.Ordinal);
        Assert.True(saveStart >= 0);
        var commandStart = source.IndexOf(
            "public async Task<ManagerCommandResult> SaveCommandAsync(",
            saveStart,
            StringComparison.Ordinal);

        Assert.True(commandStart > saveStart);
        var saveMethod = source[saveStart..commandStart];
        Assert.All(
            [
                "ManagerState.RuntimeUnavailable",
                "ManagerState.ConfigCorrupt",
                "ManagerState.ConfigUnreadable",
                "ManagerState.UnsupportedSchema"
            ],
            state => Assert.Contains(
                state,
                saveMethod,
                StringComparison.Ordinal));
        Assert.Contains(
            "Manager editing is unavailable until the current state is resolved.",
            saveMethod,
            StringComparison.Ordinal);
        Assert.True(
            saveMethod.IndexOf(
                "if (State is ManagerState.RuntimeUnavailable",
                StringComparison.Ordinal)
            < saveMethod.IndexOf(
                "IsSaving = true;",
                StringComparison.Ordinal));
        Assert.Contains(
            "if (IsSaving)",
            saveMethod,
            StringComparison.Ordinal);
    }

    private static LauncherConfiguration GetConfigurationSnapshot(
        SettingsSession session,
        string propertyName)
    {
        var property = typeof(SettingsSession).GetProperty(
            propertyName,
            BindingFlags.Instance | BindingFlags.Public);
        Assert.True(
            property is not null,
            $"SettingsSession.{propertyName} must exist.");
        return Assert.IsType<LauncherConfiguration>(property!.GetValue(session));
    }

    private sealed class FailingGroupStore(LauncherConfiguration configuration)
        : IGroupStore
    {
        public Task<LauncherConfiguration> LoadAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(configuration);

        public Task SaveAsync(
            LauncherConfiguration saved,
            CancellationToken cancellationToken = default)
            => Task.FromException(
                new IOException("The settings store is unavailable."));

        public Task<LauncherConfiguration> SaveAndGetIfUnchangedAsync(
            LauncherConfiguration expectedConfiguration,
            LauncherConfiguration saved,
            CancellationToken cancellationToken = default)
            => Task.FromException<LauncherConfiguration>(
                new IOException("The settings store is unavailable."));

        public Task<string> BackUpAndResetAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(string.Empty);
    }
}
