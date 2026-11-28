using GroupsOnTaskbar.App.Windows;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class ManagerPreviewConfigurationGuardTests
{
    [Fact]
    public void Compare_accepts_identical_snapshot_with_group()
    {
        var groupId = Guid.NewGuid();
        var committedSnapshot = CreateConfiguration(groupId, "Work");
        var currentConfiguration = CreateConfiguration(groupId, "Work");

        var result = ManagerPreviewConfigurationGuard.Compare(
            groupId,
            currentConfiguration,
            committedSnapshot);

        Assert.True(result.Success);
    }

    [Fact]
    public void Compare_rejects_different_snapshot()
    {
        var groupId = Guid.NewGuid();
        var committedSnapshot = CreateConfiguration(groupId, "Work");
        var currentConfiguration = CreateConfiguration(
            groupId,
            "External");

        var result = ManagerPreviewConfigurationGuard.Compare(
            groupId,
            currentConfiguration,
            committedSnapshot);

        Assert.False(result.Success);
        Assert.Equal(
            ManagerPreviewConfigurationGuard.ConfigurationChangedMessage,
            result.Message);
    }

    [Fact]
    public void Compare_rejects_missing_group()
    {
        var configuration = LauncherConfiguration.Empty;

        var result = ManagerPreviewConfigurationGuard.Compare(
            Guid.NewGuid(),
            configuration,
            configuration);

        Assert.False(result.Success);
        Assert.Equal(
            ManagerPreviewConfigurationGuard.GroupUnavailableMessage,
            result.Message);
    }

    private static LauncherConfiguration CreateConfiguration(
        Guid groupId,
        string groupName)
        => new(
            LauncherConfiguration.CurrentSchemaVersion,
            [
                new AppGroup(
                    groupId,
                    groupName,
                    0,
                    [])
            ]);
}
