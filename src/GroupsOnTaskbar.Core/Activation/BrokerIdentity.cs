using System.Security.Cryptography;
using System.Text;

namespace GroupsOnTaskbar.Core.Activation;

public static class BrokerIdentity
{
    public static string ManagerPipeName(string sid)
        => $"TaskbarGroups.u.{HashSid(sid)}.manager";

    public static string GroupPipeName(string sid, Guid groupId)
        => $"TaskbarGroups.u.{HashSid(sid)}.g.{ValidateGroupId(groupId):N}";

    public static string ManagerMutexName(string sid)
        => $@"Local\TaskbarGroups.m.u.{HashSid(sid)}.manager";

    public static string GroupMutexName(string sid, Guid groupId)
        => $@"Local\TaskbarGroups.m.u.{HashSid(sid)}.g.{ValidateGroupId(groupId):N}";

    private static string HashSid(string sid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sid);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid));
        return Convert.ToHexStringLower(hash.AsSpan(0, 4));
    }

    private static Guid ValidateGroupId(Guid groupId)
    {
        if (groupId == Guid.Empty)
        {
            throw new ArgumentException(
                "A group ID is required.",
                nameof(groupId));
        }

        return groupId;
    }
}
