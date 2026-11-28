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
}
