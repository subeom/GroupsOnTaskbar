namespace GroupsOnTaskbar.Core.Activation;

public enum ActivationResponseKind
{
    Acknowledged,
    Rejected
}

public sealed record ActivationResponse(
    ActivationResponseKind Kind,
    Guid ActivationId,
    string? Error)
{
    public static ActivationResponse Acknowledged(Guid activationId)
        => new(ActivationResponseKind.Acknowledged, activationId, null);

    public static ActivationResponse Rejected(
        Guid activationId,
        string? error)
        => new(ActivationResponseKind.Rejected, activationId, error);
}
