namespace GroupsOnTaskbar.Tests;

public sealed class NativeManagerUiGateTests
{
    [Fact]
    public void Native_Manager_UIA_gate_is_explicitly_documented()
    {
        var scriptPath = RepositoryPathLocator.Get(
            "scripts",
            "Verify-ManagerUi.ps1");
        var acceptancePath = RepositoryPathLocator.Get(
            "docs",
            "manual-acceptance.md");
        Assert.True(File.Exists(scriptPath), "The Windows UIA gate script must exist.");

        var script = File.ReadAllText(scriptPath);
        var acceptance = File.ReadAllText(acceptancePath);
        Assert.Contains(
            "[OperatingSystem]::IsWindows()",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "throw \"This native UIA gate requires Windows.\"",
            script,
            StringComparison.Ordinal);
        Assert.All(
            [
                "ManagerConfigCorruptState",
                "ManagerCorruptExitButton",
                "ManagerConfigUnreadableState",
                "ManagerUnreadableExitButton",
                "ManagerUnsupportedSchemaState",
                "ManagerUnsupportedExitButton"
            ],
            automationId => Assert.Contains(
                automationId,
                script,
                StringComparison.Ordinal));
        Assert.Contains(
            "scripts/Verify-ManagerUi.ps1",
            acceptance,
            StringComparison.Ordinal);
        Assert.Contains(
            "Windows-only native UIA release gate",
            acceptance,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Native_Manager_UIA_gate_covers_ten_save_reopen_round_trips()
    {
        var script = File.ReadAllText(
            RepositoryPathLocator.Get(
                "scripts",
                "Verify-ManagerUi.ps1"));

        Assert.All(
            [
                "\"RoundTrip\"",
                "for ($cycle = 1; $cycle -le 10; $cycle++)",
                "-Name \"A\"",
                "-Name \"B\"",
                "-AutomationId \"ManagerGroupsRepeater\"",
                "-AutomationId \"ManagerShortcutsRepeater\"",
                "-AutomationId \"ManagerMoveGroupUpButton\"",
                "-AutomationId \"ManagerSaveButton\"",
                "Get-UiButtonChildOrder",
                "Assert-PersistedGroupOrder",
                "MANAGER_UIA_OK"
            ],
            contract => Assert.Contains(
                contract,
                script,
                StringComparison.Ordinal));
        Assert.Contains(
            "-ExpectedNames $expectedOrder",
            script,
            StringComparison.Ordinal);
        Assert.Contains(
            "-ExpectedNames $reordered",
            script,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Native_Manager_UIA_gate_snapshots_all_external_runtime_state()
    {
        var script = File.ReadAllText(
            RepositoryPathLocator.Get(
                "scripts",
                "Verify-ManagerUi.ps1"));

        Assert.All(
            [
                "$env:TEMP",
                "TaskbarGroups-ManagerUi-",
                "Move-IfExists",
                "Restore-MovedPath",
                "Save-ManagerUiExternalState",
                "Restore-ManagerUiExternalState",
                "$startFolderPath",
                "$iconOutputPath",
                "$deletionLedgerPath",
                "$syncLeasePath",
                "$resetJournalPath",
                "$writerLockPath",
                "$iconCachePath",
                "$logsPath",
                "settings-v1.pre-reset-*.json",
                ".settings-v1.json.*.tmp",
                ".entry-shortcut-deletions.json.*.tmp",
                "Remove-NewEmptyManagerUiParents",
                "function StopManagerProcessesOrThrow",
                "Tracked Manager processes are still alive",
                "Manager UIA backup root: $managerUiBackupRoot"
            ],
            contract => Assert.Contains(
                contract,
                script,
                StringComparison.Ordinal));

        var cleanup = script[
            script.LastIndexOf(
                "finally {",
                StringComparison.Ordinal)..];
        var stop = cleanup.IndexOf(
            "StopManagerProcessesOrThrow",
            StringComparison.Ordinal);
        var safe = cleanup.IndexOf(
            "if ($cleanupSafe)",
            StringComparison.Ordinal);
        var remove = cleanup.IndexOf(
            "Remove-ManagerUiTestState",
            StringComparison.Ordinal);
        var restore = cleanup.IndexOf(
            "Restore-ManagerUiExternalState",
            StringComparison.Ordinal);
        Assert.True(
            stop >= 0
            && safe > stop
            && remove > safe
            && restore > remove);
        Assert.DoesNotContain(
            "Remove-ManagerUiTestState",
            cleanup[..safe],
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Restore-ManagerUiExternalState",
            cleanup[..safe],
            StringComparison.Ordinal);
    }

    [Fact]
    public void Native_Manager_UIA_round_trip_fails_on_process_exit()
    {
        var script = File.ReadAllText(
            RepositoryPathLocator.Get(
                "scripts",
                "Verify-ManagerUi.ps1"));

        Assert.All(
            [
                "[bool] $RequireAlive = $true",
                "[switch] $FailOnProcessExit",
                "Assert-ManagerProcessAlive",
                "-RequireAlive $true",
                "Manager exited while the round-trip save was being completed.",
                "Manager exited while the round trip was closing its window."
            ],
            contract => Assert.Contains(
                contract,
                script,
                StringComparison.Ordinal));
    }

    [Fact]
    public void Native_Manager_UIA_round_trip_requires_automatic_close()
    {
        var script = File.ReadAllText(
            RepositoryPathLocator.Get(
                "scripts",
                "Verify-ManagerUi.ps1"));
        var start = script.IndexOf(
            "function Close-ManagerAfterSave",
            StringComparison.Ordinal);
        var end = script.IndexOf(
            "function Assert-PersistedGroupOrder",
            start,
            StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);

        var close = script[start..end];
        Assert.DoesNotContain(
            "ManagerCancelButton",
            close,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Invoke-UiButton",
            close,
            StringComparison.Ordinal);
        Assert.Contains(
            "$Process.HasExited",
            close,
            StringComparison.Ordinal);
        Assert.Contains(
            "throw",
            close,
            StringComparison.Ordinal);
        Assert.Contains(
            "Assert-ManagerProcessAlive",
            close,
            StringComparison.Ordinal);
    }
}
