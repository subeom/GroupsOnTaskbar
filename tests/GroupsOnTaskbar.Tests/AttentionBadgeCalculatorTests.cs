using GroupsOnTaskbar.Core.Status;

namespace GroupsOnTaskbar.Tests;

public sealed class AttentionBadgeCalculatorTests
{
    [Theory]
    [InlineData(0, 0, 0, null)]
    [InlineData(2, 0, 0, "2")]
    [InlineData(0, 1, 3, "4")]
    [InlineData(4, 50, 80, "99+")]
    [InlineData(98, 1, 0, "99")]
    [InlineData(0, 50, 50, "99+")]
    public void Attention_badge_uses_only_internal_sources(
        int missing,
        int failed,
        int repair,
        string? expected)
    {
        var badge = AttentionBadgeCalculator.Calculate(
            missingTargetCount: missing,
            launchFailureCount: failed,
            entryRepairCount: repair);

        Assert.Equal(expected, badge);
    }

    [Theory]
    [InlineData(-1, 2, -3, "2")]
    [InlineData(int.MinValue, 0, int.MinValue, null)]
    public void Negative_counts_are_clamped_to_zero(
        int missing,
        int failed,
        int repair,
        string? expected)
    {
        var badge = AttentionBadgeCalculator.Calculate(
            missing,
            failed,
            repair);

        Assert.Equal(expected, badge);
    }

    [Fact]
    public void Overflowing_nonnegative_counts_are_rejected()
    {
        Assert.Throws<OverflowException>(
            () => AttentionBadgeCalculator.Calculate(
                int.MaxValue,
                int.MaxValue,
                0));
    }
}
