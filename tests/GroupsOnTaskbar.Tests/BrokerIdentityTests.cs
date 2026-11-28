using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.Tests;

public sealed class BrokerIdentityTests
{
    private const string Sid = "S-1-5-21-1234";
    private const string SidHash = "f17d1b14";
    private static readonly Guid GroupId =
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Fact]
    public void Group_pipe_name_uses_exact_same_user_and_group_identity()
    {
        Assert.Equal(
            "TaskbarGroups.u.f17d1b14.g.0f8fad5bd9cb469fa16570867728950e",
            BrokerIdentity.GroupPipeName(Sid, GroupId));
    }

    [Fact]
    public void Manager_and_group_names_are_stable_and_distinct()
    {
        Assert.Equal(
            "TaskbarGroups.u.f17d1b14.manager",
            BrokerIdentity.ManagerPipeName(Sid));
        Assert.Equal(
            @"Local\TaskbarGroups.m.u.f17d1b14.manager",
            BrokerIdentity.ManagerMutexName(Sid));
        Assert.Equal(
            $@"Local\TaskbarGroups.m.u.{SidHash}.g.{GroupId:N}",
            BrokerIdentity.GroupMutexName(Sid, GroupId));

        Assert.NotEqual(
            BrokerIdentity.ManagerPipeName(Sid),
            BrokerIdentity.GroupPipeName(Sid, GroupId));
        Assert.NotEqual(
            BrokerIdentity.ManagerMutexName(Sid),
            BrokerIdentity.GroupMutexName(Sid, GroupId));
    }

    [Fact]
    public void Names_never_contain_group_guid_hyphens()
    {
        Assert.DoesNotContain(
            GroupId.ToString("D"),
            BrokerIdentity.GroupPipeName(Sid, GroupId),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            GroupId.ToString("D"),
            BrokerIdentity.GroupMutexName(Sid, GroupId),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Identity_names_are_repeatable()
    {
        Assert.Equal(
            BrokerIdentity.GroupPipeName(Sid, GroupId),
            BrokerIdentity.GroupPipeName(Sid, GroupId));
        Assert.Equal(
            BrokerIdentity.ManagerMutexName(Sid),
            BrokerIdentity.ManagerMutexName(Sid));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void Invalid_SID_is_rejected(string? sid)
    {
        Assert.ThrowsAny<ArgumentException>(
            () => BrokerIdentity.ManagerPipeName(sid!));
        Assert.ThrowsAny<ArgumentException>(
            () => BrokerIdentity.ManagerMutexName(sid!));
        Assert.ThrowsAny<ArgumentException>(
            () => BrokerIdentity.GroupPipeName(sid!, GroupId));
        Assert.ThrowsAny<ArgumentException>(
            () => BrokerIdentity.GroupMutexName(sid!, GroupId));
    }

    [Fact]
    public void Empty_group_identity_is_rejected()
    {
        Assert.Throws<ArgumentException>(
            () => BrokerIdentity.GroupPipeName(Sid, Guid.Empty));
        Assert.Throws<ArgumentException>(
            () => BrokerIdentity.GroupMutexName(Sid, Guid.Empty));
    }
}
