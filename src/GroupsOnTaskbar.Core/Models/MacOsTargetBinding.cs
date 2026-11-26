namespace GroupsOnTaskbar.Core.Models;

public sealed record MacOsTargetBinding(
    string BundlePath,
    string? BundleIdentifier,
    string? BookmarkDataBase64);
