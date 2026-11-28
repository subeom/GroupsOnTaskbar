namespace GroupsOnTaskbar.Core.Activation;

public enum ActivationResponseKind
{
    Ack,
    Rejected
}

public sealed record ActivationResponse(
    ActivationResponseKind Kind,
    Guid ActivationId,
    string? Error)
{
    public static ActivationResponse Ack(Guid activationId)
        => new(ActivationResponseKind.Ack, activationId, null);

    public static ActivationResponse Rejected(
        Guid activationId,
        string? error)
        => new(ActivationResponseKind.Rejected, activationId, error);
}
