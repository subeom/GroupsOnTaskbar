using System.Security.Cryptography;
using System.Text;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Launch;

public static class IconCacheKey
{
    public static string Create(string path, DateTimeOffset lastWriteUtc)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!WindowsTargetPathPolicy.TryNormalize(path, out var normalizedPath))
        {
            throw new ArgumentException("The path must be an absolute Windows path.", nameof(path));
        }

        var input = string.Concat(
            normalizedPath.ToUpperInvariant(),
            "|",
            lastWriteUtc.UtcTicks);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return $"{Convert.ToHexStringLower(digest)}.png";
    }
}
