namespace GroupsOnTaskbar.Core.Activation;

public static class GroupAumid
{
    public const string Prefix = "com.subeom.taskbargroups.group.";
    public const string Manager = "com.subeom.taskbargroups.manager";

    public static string For(Guid groupId)
    {
        if (groupId == Guid.Empty)
        {
            throw new ArgumentException("The group ID must not be empty.", nameof(groupId));
        }

        return Prefix + groupId.ToString("N").ToLowerInvariant();
    }
}
