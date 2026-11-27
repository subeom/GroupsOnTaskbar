using System.Globalization;

namespace GroupsOnTaskbar.Core.Status;

public static class AttentionBadgeCalculator
{
    public static string? Calculate(
        int missingTargetCount,
        int launchFailureCount,
        int entryRepairCount)
    {
        var count = checked(
            Math.Max(0, missingTargetCount)
            + Math.Max(0, launchFailureCount)
            + Math.Max(0, entryRepairCount));

        return count switch
        {
            0 => null,
            > 99 => "99+",
            _ => count.ToString(CultureInfo.InvariantCulture)
        };
    }
}
