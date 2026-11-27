using System.Reflection;
using GroupsOnTaskbar.Core.Launch;

namespace GroupsOnTaskbar.Tests;

public sealed class LaunchContractTests
{
    [Fact]
    public void LaunchAsync_CancellationTokenIsOptional()
    {
        var method = typeof(IAppLaunchService).GetMethod(
            nameof(IAppLaunchService.LaunchAsync),
            BindingFlags.Instance | BindingFlags.Public);

        Assert.NotNull(method);
        var cancellationToken = Assert.Single(
            method!.GetParameters(),
            parameter => parameter.ParameterType == typeof(CancellationToken));
        Assert.True(cancellationToken.IsOptional);
        Assert.True(cancellationToken.HasDefaultValue);
    }

    [Fact]
    public void IAppLaunchService_DoesNotExposeSynchronousLaunch()
    {
        Assert.DoesNotContain(
            typeof(IAppLaunchService).GetMethods(),
            method => method.Name == "Launch");
    }

    [Fact]
    public void LaunchResult_StatusOnlyConstructionDefaultsMetadataAndDeconstructs()
    {
        var result = new LaunchResult(LaunchStatus.AcceptedUnconfirmed);

        Assert.Equal(LaunchStatus.AcceptedUnconfirmed, result.Status);
        Assert.Null(result.ProcessId);
        Assert.Null(result.NativeErrorCode);
        Assert.Null(result.UserMessage);
        Assert.Null(result.ConfirmedAtUtc);

        var (status, processId, nativeErrorCode, userMessage, confirmedAtUtc) = result;
        Assert.Equal(result.Status, status);
        Assert.Equal(result.ProcessId, processId);
        Assert.Equal(result.NativeErrorCode, nativeErrorCode);
        Assert.Equal(result.UserMessage, userMessage);
        Assert.Equal(result.ConfirmedAtUtc, confirmedAtUtc);
    }

    [Fact]
    public void LaunchResult_NamedPartialConstructionDefaultsOtherMetadata()
    {
        var result = new LaunchResult(
            LaunchStatus.LaunchRejected,
            UserMessage: "x");

        Assert.Equal(LaunchStatus.LaunchRejected, result.Status);
        Assert.Null(result.ProcessId);
        Assert.Null(result.NativeErrorCode);
        Assert.Equal("x", result.UserMessage);
        Assert.Null(result.ConfirmedAtUtc);

        var (status, processId, nativeErrorCode, userMessage, confirmedAtUtc) = result;
        Assert.Equal(LaunchStatus.LaunchRejected, status);
        Assert.Null(processId);
        Assert.Null(nativeErrorCode);
        Assert.Equal("x", userMessage);
        Assert.Null(confirmedAtUtc);
        Assert.Equal(
            result,
            new LaunchResult(LaunchStatus.LaunchRejected, "x"));
    }

    [Fact]
    public void LaunchResult_LegacyTwoFieldDeconstructionReturnsStatusAndMessage()
    {
        var result = new LaunchResult(
            LaunchStatus.AccessDenied,
            "Windows denied access to this shortcut.");

        var (status, userMessage) = result;

        Assert.Equal(result.Status, status);
        Assert.Equal(result.UserMessage, userMessage);
    }

    [Fact]
    public void LaunchResult_RecordEqualityAndWithExpressionsRemainAvailable()
    {
        var result = new LaunchResult(
            LaunchStatus.Started,
            4242,
            null,
            null,
            DateTimeOffset.UtcNow);

        Assert.Equal(result, result with { });
        Assert.NotEqual(result, result with { UserMessage = "Started." });
    }
}
