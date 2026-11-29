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
            "var existingWindow = _managerWindow;",
            "var session = new SettingsSession(");
        Assert.Contains(
            "ManagerWindowStateTransition.ShouldRebuildManagerViewModel(",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "SetManagerState(",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.True(
            existingWindowBranch.IndexOf(
                "existingWindow.Close();",
                StringComparison.Ordinal)
            > existingWindowBranch.IndexOf(
                "ManagerWindowStateTransition.ShouldRebuildManagerViewModel(",
                StringComparison.Ordinal));
        Assert.True(
            existingWindowBranch.IndexOf(
                "SetManagerState(",
                StringComparison.Ordinal)
            < existingWindowBranch.IndexOf(
                "existingWindow.Activate();",
                StringComparison.Ordinal));
        Assert.Contains(
            "GetBlockedTransitionMessage(",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "ShouldRefreshTargetAvailability(",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "existingWindow.ViewModel\n"
            + "                            .RefreshTargetAvailability();",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.True(
            existingWindowBranch.IndexOf(
                ".RefreshTargetAvailability();",
                StringComparison.Ordinal)
            < existingWindowBranch.IndexOf(
                "existingWindow.Activate();",
                StringComparison.Ordinal));
        Assert.Contains(
            "blockedTransitionMessage",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "existingWindow.ViewModel",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.Contains(
            "existingWindow.ViewModel.SetErrorMessage(",
            existingWindowBranch,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "effectiveRuntimeUnavailableMessage",
            existingWindowBranch,
            StringComparison.Ordinal);

        var transitionSource = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Windows",
                "ManagerWindowStateTransition.cs"));
        Assert.Contains(
            "ShouldRebuildManagerViewModel(",
            transitionSource,
            StringComparison.Ordinal);
        Assert.All(
            [
                "ConfigurationLoadKind.Loaded",
                "ConfigurationLoadKind.MigratedFromV1",
                "ConfigurationLoadKind.Missing"
            ],
            kind => Assert.Contains(
                kind,
                transitionSource,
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
        Assert.Contains(
            "public void OpenRuntimeUnavailable(\n"
            + "        ConfigurationLoadState? startupLoadState,",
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
            "private async Task<LauncherConfiguration?> ReconcileManagerEntriesAsync");

        Assert.Contains(
            "state = await _groupStore.LoadStateAsync();",
            openManager,
            StringComparison.Ordinal);
        var refreshedState = openManager.IndexOf(
            "var refreshedState = state with",
            StringComparison.Ordinal);
        var refreshedOpen = openManager.IndexOf(
            "_managerWindowController.Open(refreshedState);",
            refreshedState + 1,
            StringComparison.Ordinal);
        Assert.True(refreshedState >= 0 && refreshedOpen > refreshedState);
        Assert.Contains(
            "reconciledConfiguration ?? fallbackConfiguration",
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

    [Fact]
    public void Manager_preview_handler_is_required_and_wired()
    {
        var controllerSource = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Windows",
                "ManagerWindowController.cs"));
        var constructor = GetRange(
            controllerSource,
            "public ManagerWindowController(",
            "public void Open()");
        var windowWiring = GetRange(
            controllerSource,
            "var window = new ManagerWindow(viewModel);",
            "window.CancelRequested +=");
        var appSource = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "App.xaml.cs"));
        var managerConstruction = GetRange(
            appSource,
            "_managerWindowController = new ManagerWindowController(",
            "_mainWindow.AppWindow.Hide();");

        Assert.Contains(
            "Func<Guid, LauncherConfiguration, Task<ManagerCommandResult>>",
            constructor,
            StringComparison.Ordinal);
        Assert.Contains(
            "previewFanAsync,",
            constructor,
            StringComparison.Ordinal);
        Assert.Contains(
            "_previewFanAsync = previewFanAsync",
            constructor,
            StringComparison.Ordinal);
        Assert.Contains(
            "window.PreviewFanHandlerAsync = _previewFanAsync;",
            windowWiring,
            StringComparison.Ordinal);
        Assert.Contains(
            "PreviewGroupFanAsync,",
            managerConstruction,
            StringComparison.Ordinal);
        Assert.Contains(
            "ViewModel.CommittedSnapshot",
            File.ReadAllText(
                RepositoryPathLocator.Get(
                    "src",
                    "GroupsOnTaskbar.App",
                    "ManagerWindow.xaml.cs")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Child_preview_fingerprint_handoff_is_an_explicit_Task16_gate()
    {
        var source = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "Windows",
                "ManagerPreviewConfigurationGuard.cs"));

        Assert.Contains(
            "Task16",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "child preview fingerprint handoff",
            source,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "TODO",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void App_group_preview_uses_existing_entry_host_flow_without_waiting()
    {
        var source = File.ReadAllText(
            RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                "App.xaml.cs"));
        var preview = GetRange(
            source,
            "private async Task<ManagerCommandResult> PreviewGroupFanAsync(",
            "private async Task ToggleLauncherAsync");

        Assert.Contains(
            "groupId == Guid.Empty",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "LauncherConfiguration committedSnapshot",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "await _configurationLoadGate.WaitAsync();",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "currentConfiguration = await _groupStore.LoadAsync();",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "ManagerPreviewConfigurationGuard.Compare(",
            preview,
            StringComparison.Ordinal);
        var compare = preview.IndexOf(
            "ManagerPreviewConfigurationGuard.Compare(",
            StringComparison.Ordinal);
        var processStart = preview.IndexOf(
            "Process.Start(startInfo)",
            StringComparison.Ordinal);
        Assert.True(compare >= 0 && processStart > compare);
        Assert.Contains(
            "if (!previewValidation.Success)",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "Environment.ProcessPath",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "Path.GetDirectoryName(executablePath)",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "Directory.Exists(workingDirectory)",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "UseShellExecute = true",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "FileName = executablePath",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "Arguments = $\"--group {groupId:D}\"",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "WorkingDirectory = workingDirectory",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "Process.Start(startInfo)",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "process is null",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"Group fan preview request was accepted.\"",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "catch (Exception exception)",
            preview,
            StringComparison.Ordinal);
        Assert.Contains(
            "exception);",
            preview,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "WaitForExit",
            preview,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "_logger",
            preview,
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
