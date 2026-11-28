namespace GroupsOnTaskbar.Core.Activation;

public enum ApplicationMode
{
    Manager,
    EntryHost
}

public sealed record CommandLineOptions(
    ApplicationMode Mode,
    Guid? GroupId,
    string? Error)
{
    public bool IsValid => Error is null;

    public static CommandLineOptions Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0
            || arguments is ["--manager"])
        {
            return new(ApplicationMode.Manager, null, null);
        }

        if (arguments.Count == 2
            && arguments[0] == "--group"
            && Guid.TryParseExact(arguments[1], "D", out var groupId)
            && groupId != Guid.Empty)
        {
            return new(ApplicationMode.EntryHost, groupId, null);
        }

        return new(
            ApplicationMode.Manager,
            null,
            "Supported launch modes are --manager or --group <GUID>.");
    }
}
