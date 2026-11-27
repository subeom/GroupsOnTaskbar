using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.Tests;

public sealed class ActivationStateMachineTests
{
    [Theory]
    [InlineData(ActivationState.Hidden, ActivationCommand.Toggle, ActivationState.Opening)]
    [InlineData(ActivationState.Opening, ActivationCommand.Hide, ActivationState.Closing)]
    [InlineData(ActivationState.Opening, ActivationCommand.OpeningCompleted, ActivationState.Visible)]
    [InlineData(ActivationState.Visible, ActivationCommand.Toggle, ActivationState.Closing)]
    [InlineData(ActivationState.Visible, ActivationCommand.Hide, ActivationState.Closing)]
    [InlineData(ActivationState.Closing, ActivationCommand.Toggle, ActivationState.Opening)]
    [InlineData(ActivationState.Closing, ActivationCommand.Hide, ActivationState.Closing)]
    [InlineData(ActivationState.Closing, ActivationCommand.ClosingCompleted, ActivationState.Hidden)]
    public void Apply_MapsRequiredTransitions(
        ActivationState current,
        ActivationCommand command,
        ActivationState expected)
    {
        var machine = new ActivationStateMachine(current, epoch: 4);

        var transition = machine.Apply(command, epoch: 5);

        Assert.Equal(expected, transition.State);
    }

    [Fact]
    public void Older_hide_is_discarded_after_new_show()
    {
        var machine = new ActivationStateMachine(ActivationState.Closing, epoch: 10);
        var newerShow = machine.Apply(ActivationCommand.Toggle, epoch: 11);
        var staleHide = machine.Apply(ActivationCommand.ClosingCompleted, epoch: 10);

        Assert.Equal(ActivationState.Opening, newerShow.State);
        Assert.Equal(ActivationState.Opening, staleHide.State);
        Assert.Equal(11, staleHide.Epoch);
        Assert.False(staleHide.AnimateOpen);
        Assert.False(staleHide.AnimateClose);
    }

    [Fact]
    public void Repeated_show_preserves_opening_epoch_for_completion()
    {
        var machine = new ActivationStateMachine(ActivationState.Opening, epoch: 10);

        var repeatedShow = machine.Apply(ActivationCommand.Show, epoch: 11);
        var completion = machine.Apply(ActivationCommand.OpeningCompleted, epoch: 10);

        Assert.Equal(ActivationState.Opening, repeatedShow.State);
        Assert.Equal(10, repeatedShow.Epoch);
        Assert.Equal(ActivationState.Opening, completion.Previous);
        Assert.Equal(ActivationState.Visible, completion.State);
        Assert.Equal(10, completion.Epoch);
        Assert.Equal(ActivationState.Visible, machine.State);
        Assert.Equal(10, machine.Epoch);
    }

    [Fact]
    public void Repeated_hide_preserves_closing_epoch_for_completion()
    {
        var machine = new ActivationStateMachine(ActivationState.Closing, epoch: 10);

        var repeatedHide = machine.Apply(ActivationCommand.Hide, epoch: 11);
        var completion = machine.Apply(ActivationCommand.ClosingCompleted, epoch: 10);

        Assert.Equal(ActivationState.Closing, repeatedHide.State);
        Assert.Equal(10, repeatedHide.Epoch);
        Assert.Equal(ActivationState.Closing, completion.Previous);
        Assert.Equal(ActivationState.Hidden, completion.State);
        Assert.Equal(10, completion.Epoch);
        Assert.Equal(ActivationState.Hidden, machine.State);
        Assert.Equal(10, machine.Epoch);
    }

    public static TheoryData<
        ActivationState,
        ActivationCommand,
        ActivationState,
        bool,
        bool> TransitionMatrix => new()
    {
        { ActivationState.Hidden, ActivationCommand.Show, ActivationState.Opening, true, false },
        { ActivationState.Hidden, ActivationCommand.Toggle, ActivationState.Opening, true, false },
        { ActivationState.Hidden, ActivationCommand.Hide, ActivationState.Hidden, false, false },
        { ActivationState.Hidden, ActivationCommand.OpeningCompleted, ActivationState.Hidden, false, false },
        { ActivationState.Hidden, ActivationCommand.ClosingCompleted, ActivationState.Hidden, false, false },
        { ActivationState.Hidden, ActivationCommand.Quit, ActivationState.Hidden, false, false },

        { ActivationState.Opening, ActivationCommand.Show, ActivationState.Opening, false, false },
        { ActivationState.Opening, ActivationCommand.Toggle, ActivationState.Closing, false, true },
        { ActivationState.Opening, ActivationCommand.Hide, ActivationState.Closing, false, true },
        { ActivationState.Opening, ActivationCommand.OpeningCompleted, ActivationState.Visible, false, false },
        { ActivationState.Opening, ActivationCommand.ClosingCompleted, ActivationState.Opening, false, false },
        { ActivationState.Opening, ActivationCommand.Quit, ActivationState.Hidden, false, false },

        { ActivationState.Visible, ActivationCommand.Show, ActivationState.Visible, false, false },
        { ActivationState.Visible, ActivationCommand.Toggle, ActivationState.Closing, false, true },
        { ActivationState.Visible, ActivationCommand.Hide, ActivationState.Closing, false, true },
        { ActivationState.Visible, ActivationCommand.OpeningCompleted, ActivationState.Visible, false, false },
        { ActivationState.Visible, ActivationCommand.ClosingCompleted, ActivationState.Visible, false, false },
        { ActivationState.Visible, ActivationCommand.Quit, ActivationState.Hidden, false, false },

        { ActivationState.Closing, ActivationCommand.Show, ActivationState.Opening, true, false },
        { ActivationState.Closing, ActivationCommand.Toggle, ActivationState.Opening, true, false },
        { ActivationState.Closing, ActivationCommand.Hide, ActivationState.Closing, false, false },
        { ActivationState.Closing, ActivationCommand.OpeningCompleted, ActivationState.Closing, false, false },
        { ActivationState.Closing, ActivationCommand.ClosingCompleted, ActivationState.Hidden, false, false },
        { ActivationState.Closing, ActivationCommand.Quit, ActivationState.Hidden, false, false }
    };

    [Theory]
    [MemberData(nameof(TransitionMatrix))]
    public void Apply_CoversEveryStateAndCommandCombination(
        ActivationState current,
        ActivationCommand command,
        ActivationState expected,
        bool animateOpen,
        bool animateClose)
    {
        var machine = new ActivationStateMachine(current, epoch: 4);

        var transition = machine.Apply(command, epoch: 5);
        var expectedEpoch = current == expected ? 4 : 5;

        Assert.True(Enum.IsDefined(transition.State));
        Assert.Equal(current, transition.Previous);
        Assert.Equal(expected, transition.State);
        Assert.Equal(expectedEpoch, transition.Epoch);
        Assert.Equal(animateOpen, transition.AnimateOpen);
        Assert.Equal(animateClose, transition.AnimateClose);
        Assert.Equal(expected, machine.State);
        Assert.Equal(expectedEpoch, machine.Epoch);

        if (command == ActivationCommand.OpeningCompleted
            && current != ActivationState.Opening)
        {
            Assert.Equal(current, transition.State);
        }

        if (command == ActivationCommand.ClosingCompleted
            && current != ActivationState.Closing)
        {
            Assert.Equal(current, transition.State);
        }
    }
}
