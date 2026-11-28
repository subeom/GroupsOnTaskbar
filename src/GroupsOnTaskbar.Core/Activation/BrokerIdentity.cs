using System.Security.Cryptography;
using System.Text;

namespace GroupsOnTaskbar.Core.Activation;

public static class BrokerIdentity
{
    private const int MaximumSubauthorityCount = 15;
    private const ulong MaximumIdentifierAuthority = (1UL << 48) - 1;

    public static string ManagerPipeName(string sid)
        => $"TaskbarGroups.u.{HashSid(sid)}.manager";

    public static string GroupPipeName(string sid, Guid groupId)
        => $"TaskbarGroups.u.{HashSid(sid)}.g.{ValidateGroupId(groupId):N}";

    public static string ManagerMutexName(string sid)
        => $@"Local\TaskbarGroups.m.u.{HashSid(sid)}.manager";

    public static string GroupMutexName(string sid, Guid groupId)
        => $@"Local\TaskbarGroups.m.u.{HashSid(sid)}.g.{ValidateGroupId(groupId):N}";

    public static string ValidateSid(string sid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sid);

        var parts = sid.Split('-');
        var valid =
            parts.Length is >= 4 and <= 3 + MaximumSubauthorityCount
            && string.Equals(parts[0], "S", StringComparison.Ordinal)
            && IsValidRevision(parts[1])
            && IsValidIdentifierAuthority(parts[2])
            && parts.AsSpan(3).ToArray().All(
                part => IsDecimalWithinRange(part, uint.MaxValue));
        if (!valid)
        {
            throw new ArgumentException(
                "A valid Windows SID is required.",
                nameof(sid));
        }

        return sid;
    }

    private static string HashSid(string sid)
    {
        ValidateSid(sid);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid));
        return Convert.ToHexStringLower(hash.AsSpan(0, 4));
    }

    private static bool IsValidIdentifierAuthority(string value)
        => value.StartsWith("0x", StringComparison.Ordinal)
            ? IsHexadecimalWithinRange(
                value.AsSpan(2),
                MaximumIdentifierAuthority)
            : IsDecimalWithinRange(value, MaximumIdentifierAuthority);

    private static bool IsValidRevision(string value)
        => TryParseDecimal(value, byte.MaxValue, out var revision)
            && revision == 1;

    private static bool IsDecimalWithinRange(
        ReadOnlySpan<char> value,
        ulong maximum)
        => TryParseDecimal(value, maximum, out _);

    private static bool TryParseDecimal(
        ReadOnlySpan<char> value,
        ulong maximum,
        out ulong result)
    {
        result = 0;
        if (value.IsEmpty)
        {
            return false;
        }

        ulong parsed = 0;
        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }

            var digit = (ulong)(character - '0');
            if (digit > maximum
                || parsed > (maximum - digit) / 10)
            {
                return false;
            }

            parsed = parsed * 10 + digit;
        }

        result = parsed;
        return true;
    }

    private static bool IsHexadecimalWithinRange(
        ReadOnlySpan<char> value,
        ulong maximum)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        ulong result = 0;
        foreach (var character in value)
        {
            int digit;
            if (character is >= '0' and <= '9')
            {
                digit = character - '0';
            }
            else if (character is >= 'a' and <= 'f')
            {
                digit = character - 'a' + 10;
            }
            else if (character is >= 'A' and <= 'F')
            {
                digit = character - 'A' + 10;
            }
            else
            {
                return false;
            }

            if (result > (maximum - (uint)digit) / 16)
            {
                return false;
            }

            result = result * 16 + (uint)digit;
        }

        return true;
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
