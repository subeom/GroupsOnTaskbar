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

    private long transitionEpoch = epoch;

    public ActivationTransition Apply(
        ActivationCommand command,
        long epoch)
    {
        var isAnimationCallback = command is ActivationCommand.OpeningCompleted
            or ActivationCommand.ClosingCompleted;
        var isRequest = command is ActivationCommand.Show
            or ActivationCommand.Toggle
            or ActivationCommand.Hide
            or ActivationCommand.Quit;
        if (!isAnimationCallback && !isRequest)
        {
            return new(
                State,
                State,
                Epoch,
                AnimateOpen: false,
                AnimateClose: false);
        }

        var comparisonEpoch = isAnimationCallback
            ? transitionEpoch
            : Epoch;
        if (epoch < comparisonEpoch)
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
        if (isRequest)
        {
            Epoch = epoch;
            if (next != previous || command == ActivationCommand.Quit)
            {
                State = next;
                transitionEpoch = epoch;
            }
        }
        else if (next != previous)
        {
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
