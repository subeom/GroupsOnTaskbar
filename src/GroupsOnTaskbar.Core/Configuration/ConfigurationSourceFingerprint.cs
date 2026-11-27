using System.Security.Cryptography;

namespace GroupsOnTaskbar.Core.Configuration;

/// <summary>
/// Identifies configuration source bytes by length and uppercase hexadecimal SHA-256.
/// </summary>
public sealed record ConfigurationSourceFingerprint(long Length, string Sha256Hex)
{
    public static ConfigurationSourceFingerprint Create(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return new ConfigurationSourceFingerprint(
            bytes.LongLength,
            Convert.ToHexString(SHA256.HashData(bytes)));
    }

    public bool Matches(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Length == bytes.LongLength
            && string.Equals(
                Sha256Hex,
                Convert.ToHexString(SHA256.HashData(bytes)),
                StringComparison.OrdinalIgnoreCase);
    }

    public bool Equals(ConfigurationSourceFingerprint? other)
    {
        return ReferenceEquals(this, other)
            || (other is not null
                && Length == other.Length
                && string.Equals(
                    Sha256Hex,
                    other.Sha256Hex,
                    StringComparison.OrdinalIgnoreCase));
    }

    public override int GetHashCode()
        => HashCode.Combine(
            Length,
            Sha256Hex is null
                ? 0
                : StringComparer.OrdinalIgnoreCase.GetHashCode(Sha256Hex));
}
