namespace GroupsOnTaskbar.Core.Activation;

public sealed record ActivationTransition(
    ActivationState Previous,
    ActivationState State,
    long Epoch,
    bool AnimateOpen,
    bool AnimateClose);

public sealed class ActivationStateMachine(
    ActivationState state = ActivationState.Hidden,
    long epoch = 0)
{
    public ActivationState State { get; private set; } = state;

    public long Epoch { get; private set; } = epoch;

    public ActivationTransition Apply(
        ActivationCommand command,
        long epoch)
    {
        if (epoch < Epoch)
        {
            return new(
                State,
                State,
                Epoch,
                AnimateOpen: false,
                AnimateClose: false);
        }

        var previous = State;
        var next = command switch
        {
            ActivationCommand.Show when State is ActivationState.Hidden
                or ActivationState.Closing => ActivationState.Opening,
            ActivationCommand.Toggle when State is ActivationState.Hidden
                or ActivationState.Closing => ActivationState.Opening,
            ActivationCommand.Toggle when State is ActivationState.Opening
                or ActivationState.Visible => ActivationState.Closing,
            ActivationCommand.Hide when State is ActivationState.Opening
                or ActivationState.Visible => ActivationState.Closing,
            ActivationCommand.Hide => State,
            ActivationCommand.OpeningCompleted
                when State == ActivationState.Opening => ActivationState.Visible,
            ActivationCommand.ClosingCompleted
                when State == ActivationState.Closing => ActivationState.Hidden,
            ActivationCommand.Quit => ActivationState.Hidden,
            _ => State
        };
        if (next != previous)
        {
            Epoch = epoch;
            State = next;
        }

        return new(
            previous,
            State,
            Epoch,
            AnimateOpen: previous != ActivationState.Opening
                && State == ActivationState.Opening,
            AnimateClose: previous != ActivationState.Closing
                && State == ActivationState.Closing);
    }
}
