namespace GroupsOnTaskbar.Core.Activation;

public static class BrokerProtocol
{
    public const int CurrentVersion = 1;
}

public sealed record ActivationRequest(
    int ProtocolVersion,
    Guid ActivationId,
    Guid? GroupId,
    ActivationCommand Command,
    ActivationSource Source,
    int CursorX,
    int CursorY,
    string? TargetDisplayId,
    DateTimeOffset SentAtUtc);
