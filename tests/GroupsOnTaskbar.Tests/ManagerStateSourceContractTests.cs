namespace GroupsOnTaskbar.Tests;

public sealed class ManagerStateSourceContractTests
{
    [Fact]
    public void Manager_controller_applies_load_state_to_new_and_existing_windows()
    {
        var source = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Windows",
                "ManagerWindowController.cs"));

        Assert.Contains(
            "public void Open(ConfigurationLoadState? startupLoadState = null)",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "viewModel.SetStartupLoadState(",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            """
            viewModel.SetStartupLoadState(
                        startupLoadState,
                        _getStartupEntryRepairResults());
            """,
            source,
            StringComparison.Ordinal);

        var existingWindowBranch = GetRange(
            source,
            "if (_managerWindow is not null)",
            "var currentConfiguration = _getCurrentConfiguration();");
        Assert.Contains(
            "SetManagerState(",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.True(
            existingWindowBranch.IndexOf(
                "SetManagerState(",
                StringComparison.Ordinal)
            < existingWindowBranch.IndexOf(
                "_managerWindow.Activate();",
                StringComparison.Ordinal));
    }

    [Fact]
    public void Manager_runtime_failures_flow_through_the_view_model_state()
    {
        var source = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Windows",
                "ManagerWindowController.cs"));

        Assert.Contains(
            "viewModel.SetRuntimeUnavailable(runtimeUnavailableMessage);",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "public void OpenRuntimeUnavailable(string? message)",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void App_manager_open_receives_the_loaded_state()
    {
        var source = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "App.xaml.cs"));
        var openManager = GetRange(
            source,
            "private async Task OpenManagerAsync()",
            "private async Task ReconcileManagerEntriesAsync");

        Assert.Contains(
            "state = await _groupStore.LoadStateAsync();",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "_managerWindowController.Open(state);",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConfigurationLoadKind.Corrupt",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConfigurationLoadKind.Unreadable",
            openManager,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConfigurationLoadKind.UnsupportedSchema",
            openManager,
            StringComparison.Ordinal);
    }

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
