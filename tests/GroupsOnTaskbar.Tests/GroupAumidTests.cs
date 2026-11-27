using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.Tests;

public sealed class GroupAumidTests
{
    [Fact]
    public void For_RejectsEmptyGroupId()
    {
        var exception = Assert.Throws<ArgumentException>(() => GroupAumid.For(Guid.Empty));

        Assert.Equal("groupId", exception.ParamName);
    }

    [Fact]
    public void For_IsStableAndUsesLowercaseGuidWithoutHyphens()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        var aumid = GroupAumid.For(id);

        Assert.Equal(
            "com.subeom.taskbargroups.group.0f8fad5bd9cb469fa16570867728950e",
            aumid);
        Assert.Equal(aumid, GroupAumid.For(id));
    }

    [Fact]
    public void Manager_IsExactAndDistinctFromEveryGroup()
    {
        Assert.Equal("com.subeom.taskbargroups.manager", GroupAumid.Manager);
        Assert.NotEqual(GroupAumid.Manager, GroupAumid.For(Guid.NewGuid()));
    }
}
