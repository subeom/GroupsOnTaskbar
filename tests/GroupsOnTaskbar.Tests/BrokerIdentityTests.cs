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
    [InlineData("not-a-sid")]
    [InlineData("s-1-5-21-1234")]
    [InlineData("S")]
    [InlineData("S-1")]
    [InlineData("S-1-5")]
    [InlineData("S--5-21-1234")]
    [InlineData("S-0-5-0")]
    [InlineData("S-256-5-21-1234")]
    [InlineData("S-2-5-21-1234")]
    [InlineData("S-255-281474976710655-4294967295")]
    [InlineData("S--1-5-21-1234")]
    [InlineData("S-1--21-1234")]
    [InlineData("S-1-281474976710656-21-1234")]
    [InlineData("S-1-0x1000000000000-21-1234")]
    [InlineData("S-1-0X5-21-1234")]
    [InlineData("S-1-0x-21-1234")]
    [InlineData("S-1-0xGG-21-1234")]
    [InlineData("S-1-5-4294967296")]
    [InlineData("S-1-5-1-2-3-4-5-6-7-8-9-10-11-12-13-14-15-16")]
    [InlineData("S-1-5--1234")]
    [InlineData("S-1-5-21-1234-")]
    [InlineData("S-1-5-21-1234-extra")]
    [InlineData(" S-1-5-21-1234")]
    [InlineData("S-1-5-21-1234 ")]
    [InlineData("S-1-5-21-12\t34")]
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

    [Theory]
    [InlineData("S-1-5-0")]
    [InlineData(Sid)]
    [InlineData("S-1-0xFFFFFFFFFFFF-4294967295")]
    [InlineData("S-1-0x00aF-0")]
    [InlineData("S-1-5-1-2-3-4-5-6-7-8-9-10-11-12-13-14-15")]
    public void Valid_SID_grammar_is_accepted(string sid)
    {
        Assert.Equal(sid, BrokerIdentity.ValidateSid(sid));
        Assert.StartsWith("TaskbarGroups.u.", BrokerIdentity.ManagerPipeName(sid));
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
