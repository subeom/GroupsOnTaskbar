using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Paths;

namespace GroupsOnTaskbar.Core.Launch;

public static class IconStateHash
{
    private const string Unavailable = "<unavailable>";
    private const int IconSlotCount = 4;

    public static string For(AppGroup group)
        => For(group, null);

    public static string For(
        AppGroup group,
        IReadOnlyDictionary<Guid, string>? targetIconFingerprints)
    {
        ArgumentNullException.ThrowIfNull(group);

        var canonical = new StringBuilder();
        AppendField(canonical, "v2");
        AppendField(
            canonical,
            NormalizeBackgroundToken(group.Icon?.BackgroundPreset));

        var shortcuts = group.Shortcuts ?? [];
        var visibleShortcuts = shortcuts
            .OrderBy(shortcut => shortcut?.SortOrder ?? int.MaxValue)
            .ThenBy(shortcut => shortcut?.Id ?? Guid.Empty)
            .Take(IconSlotCount)
            .ToArray();

        for (var index = 0; index < visibleShortcuts.Length; index++)
        {
            var shortcut = visibleShortcuts[index];
            AppendField(
                canonical,
                shortcut?.Id.ToString("N") ?? Unavailable);
            AppendField(
                canonical,
                NormalizePath(shortcut?.PlatformBindings?.Windows?.Path));
            AppendField(
                canonical,
                NormalizePath(
                    shortcut?.PlatformBindings?.Windows?.LastVerifiedResolvedPath,
                    missingIsEmpty: true));
            AppendField(
                canonical,
                GetFingerprint(targetIconFingerprints, shortcut?.Id));
            AppendField(
                canonical,
                index.ToString(CultureInfo.InvariantCulture));
        }

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()));
        return Convert.ToHexStringLower(digest.AsSpan(0, 4));
    }

    private static string NormalizeBackgroundToken(string? token)
        => string.IsNullOrWhiteSpace(token)
            ? Unavailable
            : token.Trim().ToLowerInvariant();

    private static string NormalizePath(
        string? path,
        bool missingIsEmpty = false)
    {
        if (path is null)
        {
            return missingIsEmpty ? string.Empty : Unavailable;
        }

        return WindowsTargetPathPolicy.TryNormalize(path, out var normalizedPath)
            ? normalizedPath.ToUpperInvariant()
            : Unavailable;
    }

    private static string GetFingerprint(
        IReadOnlyDictionary<Guid, string>? fingerprints,
        Guid? shortcutId)
    {
        if (fingerprints is null
            || shortcutId is not { } id
            || !fingerprints.TryGetValue(id, out var fingerprint)
            || string.IsNullOrWhiteSpace(fingerprint))
        {
            return string.Empty;
        }

        return fingerprint.Trim().ToLowerInvariant();
    }

    private static void AppendField(StringBuilder builder, string value)
    {
        builder.Append(
            value.Length.ToString(CultureInfo.InvariantCulture));
        builder.Append(':');
        builder.Append(value);
        builder.Append(';');
    }
}
