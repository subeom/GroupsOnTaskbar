using System.Security.Principal;

namespace GroupsOnTaskbar.Windows.Tests;

internal static class WindowsTestFixtures
{
    public static string Sid { get; } =
        WindowsIdentity.GetCurrent().User?.Value
        ?? throw new InvalidOperationException("A current user SID is required.");

    public static Guid GroupId { get; } =
        Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
}
