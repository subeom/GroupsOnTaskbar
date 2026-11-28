namespace GroupsOnTaskbar.Tests;

public sealed class OpenManagerRoutingTests
{
    [Fact]
    public void Manager_activation_uses_state_aware_open_path()
    {
        var source = ReadAppSource();
        var route = GetRange(
            source,
            "private async Task RouteActivationAsync",
            "private async Task OpenManagerAsync");
        var managerBranch = GetRange(
            route,
            "AppRuntimeContext.Options.Mode == ApplicationMode.Manager",
            "if (AppRuntimeContext.Options.Mode != ApplicationMode.EntryHost)");

        Assert.Contains(
            "requestedGroupId is null",
            managerBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "await OpenManagerAsync();",
            managerBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "LoadLauncherConfigurationAsync",
            managerBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "await ToggleLauncherAsync(requestedGroupId);",
            route,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Launcher_Manager_request_uses_fresh_state_aware_callback()
    {
        var source = ReadAppSource();
        var launcherCreation = GetRange(
            source,
            "_launcherWindowController = new LauncherWindowController(",
            "_managerWindowController = new ManagerWindowController(");
        var openManager = GetRange(
            source,
            "private async Task OpenManagerAsync()",
            "private async Task<LauncherConfiguration?> ReconcileManagerEntriesAsync");

        Assert.Contains(
            "() => _ = OpenManagerAsync()",
            launcherCreation,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_managerWindowController?.Open()",
            launcherCreation,
            StringComparison.Ordinal);
        Assert.Contains(
            "state = await _groupStore.LoadStateAsync();",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "_managerWindowController.Open(refreshedState);",
            openManager,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Usable_manager_states_reconcile_the_latest_saved_config()
    {
        var source = ReadAppSource();
        var openManager = GetRange(
            source,
            "private async Task OpenManagerAsync()",
            "private async Task<LauncherConfiguration?> ReconcileManagerEntriesAsync");
        var reconcile = GetRange(
            source,
            "private async Task<LauncherConfiguration?> ReconcileManagerEntriesAsync",
            "private async Task OpenManagerRuntimeUnavailableAsync");

        Assert.Contains(
            "ConfigurationLoadKind.Loaded",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConfigurationLoadKind.MigratedFromV1",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConfigurationLoadKind.Missing",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "await ReconcileManagerEntriesAsync(",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "fallbackConfiguration",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "reconciledConfiguration",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "state with",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "_managerWindowController.Open(refreshedState);",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "_managerWindowController.OpenRuntimeUnavailable(",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            ".ReconcileLatestAsync(",
            reconcile,
            StringComparison.Ordinal);
        Assert.Contains(
            "token => _groupStore!.LoadAsync(token)",
            reconcile,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Task.FromResult(",
            reconcile,
            StringComparison.Ordinal);
        Assert.Contains(
            "reconcileResult.Configuration",
            reconcile,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Locked_manager_states_do_not_mutate_or_reconcile_config()
    {
        var source = ReadAppSource();
        var lockedBranch = GetRange(
            source,
            "case ConfigurationLoadKind.Corrupt",
            "default:");

        Assert.Contains(
            "ConfigurationLoadKind.Unreadable",
            lockedBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConfigurationLoadKind.UnsupportedSchema",
            lockedBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "_managerWindowController.Open(state);",
            lockedBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_currentConfiguration",
            lockedBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ReconcileManagerEntriesAsync",
            lockedBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "LoadLauncherConfigurationAsync",
            lockedBranch,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Group_launcher_keeps_generic_configuration_recovery()
    {
        var source = ReadAppSource();
        var toggle = GetRange(
            source,
            "private async Task ToggleLauncherAsync",
            "private async Task<bool> LoadLauncherConfigurationAsync");

        Assert.Contains(
            "LoadLauncherConfigurationAsync(",
            toggle,
            StringComparison.Ordinal);
        Assert.Contains(
            "requestedGroupId: requestedGroupId",
            toggle,
            StringComparison.Ordinal);
        Assert.Contains(
            "_launcherWindowController!.Toggle();",
            toggle,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Manager_state_load_failures_open_runtime_state_without_exiting()
    {
        var source = ReadAppSource();
        var openManager = GetRange(
            source,
            "private async Task OpenManagerAsync()",
            "private async Task<LauncherConfiguration?> ReconcileManagerEntriesAsync");
        var unavailable = GetRange(
            source,
            "private async Task OpenManagerRuntimeUnavailableAsync",
            "private async Task ToggleLauncherAsync");

        Assert.Contains(
            "catch (Exception exception)",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "await OpenManagerRuntimeUnavailableAsync(exception);",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "OpenRuntimeUnavailable(",
            unavailable,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "RequestExit();",
            openManager,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "ShowStartupLoadFailureDialogAsync",
            openManager,
            StringComparison.Ordinal);
    }

    private static string ReadAppSource()
        => File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "App.xaml.cs"));

    private static string GetRange(
        string source,
        string startText,
        string endText)
    {
        var start = source.IndexOf(startText, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Start text was not found: {startText}");
        var end = source.IndexOf(
            endText,
            start + startText.Length,
            StringComparison.Ordinal);
        Assert.True(end > start, $"End text was not found: {endText}");
        return source[start..end];
    }
}
