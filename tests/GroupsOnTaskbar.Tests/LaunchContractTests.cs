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

    [Theory]
    [MemberData(nameof(ValidLaunchResultStates))]
    public void LaunchResult_ValidStateConstructionPreservesMetadata(
        LaunchStatus status,
        int? processId,
        int? nativeErrorCode,
        string? userMessage,
        DateTimeOffset? confirmedAtUtc)
    {
        var result = new LaunchResult(
            status,
            processId,
            nativeErrorCode,
            userMessage,
            confirmedAtUtc);

        Assert.Equal(status, result.Status);
        Assert.Equal(processId, result.ProcessId);
        Assert.Equal(nativeErrorCode, result.NativeErrorCode);
        Assert.Equal(userMessage, result.UserMessage);
        Assert.Equal(confirmedAtUtc, result.ConfirmedAtUtc);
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
    public void LaunchResult_TwoArgumentOverloadAndDeconstructionReturnStatusAndMessage()
    {
        var result = new LaunchResult(
            LaunchStatus.LaunchRejected,
            "Windows could not start this shortcut.");

        var (status, userMessage) = result;

        Assert.Equal(result.Status, status);
        Assert.Equal(result.UserMessage, userMessage);
        Assert.Null(result.ProcessId);
        Assert.Null(result.NativeErrorCode);
        Assert.Null(result.ConfirmedAtUtc);
    }

    [Fact]
    public void LaunchResult_RecordEqualityAndHashCodeUseAllGetOnlyData()
    {
        var confirmedAtUtc = new DateTimeOffset(
            2026,
            11,
            28,
            0,
            0,
            0,
            TimeSpan.Zero);
        var result = new LaunchResult(
            LaunchStatus.Started,
            4242,
            null,
            null,
            confirmedAtUtc);
        var equal = new LaunchResult(
            LaunchStatus.Started,
            4242,
            null,
            null,
            confirmedAtUtc);
        var different = new LaunchResult(
            LaunchStatus.Started,
            4242,
            null,
            "Started.",
            confirmedAtUtc);

        Assert.Equal(result, result with { });
        Assert.Equal(result, equal);
        Assert.True(result == equal);
        Assert.Equal(result.GetHashCode(), equal.GetHashCode());
        Assert.NotEqual(result, different);
    }

    [Fact]
    public void LaunchResult_ExposesOnlyExpectedGetOnlyProperties()
    {
        var expectedPropertyNames = new[]
        {
            nameof(LaunchResult.Status),
            nameof(LaunchResult.ProcessId),
            nameof(LaunchResult.NativeErrorCode),
            nameof(LaunchResult.UserMessage),
            nameof(LaunchResult.ConfirmedAtUtc)
        }.OrderBy(name => name, StringComparer.Ordinal);
        var properties = typeof(LaunchResult).GetProperties(
            BindingFlags.Instance | BindingFlags.Public);

        Assert.Equal(
            expectedPropertyNames,
            properties
                .Select(property => property.Name)
                .OrderBy(name => name, StringComparer.Ordinal));
        Assert.Empty(
            typeof(LaunchResult).GetFields(
                BindingFlags.Instance | BindingFlags.Public));

        foreach (var property in properties)
        {
            var setter = property.SetMethod;
            Assert.True(setter is null || !setter.IsPublic);

            if (setter is not null)
            {
                Assert.DoesNotContain(
                    typeof(System.Runtime.CompilerServices.IsExternalInit),
                    setter.ReturnParameter.GetRequiredCustomModifiers());
            }
        }
    }

    [Theory]
    [MemberData(nameof(InvalidLaunchResultStates))]
    public void LaunchResult_ContradictoryStateThrowsArgumentException(
        LaunchStatus status,
        int? processId,
        int? nativeErrorCode,
        string? userMessage,
        DateTimeOffset? confirmedAtUtc,
        bool expectsOutOfRangeException,
        string expectedParameterName)
    {
        ArgumentException exception = expectsOutOfRangeException
            ? Assert.Throws<ArgumentOutOfRangeException>(
                () => new LaunchResult(
                    status,
                    processId,
                    nativeErrorCode,
                    userMessage,
                    confirmedAtUtc))
            : Assert.Throws<ArgumentException>(
                () => new LaunchResult(
                    status,
                    processId,
                    nativeErrorCode,
                    userMessage,
                    confirmedAtUtc));

        Assert.Equal(expectedParameterName, exception.ParamName);
    }

    [Theory]
    [InlineData(LaunchStatus.Started, true, nameof(LaunchResult.ProcessId))]
    [InlineData(
        LaunchStatus.ActivatedExisting,
        false,
        nameof(LaunchResult.ConfirmedAtUtc))]
    [InlineData(
        LaunchStatus.AccessDenied,
        false,
        nameof(LaunchResult.NativeErrorCode))]
    [InlineData(
        LaunchStatus.ElevationRequired,
        false,
        nameof(LaunchResult.NativeErrorCode))]
    public void LaunchResult_TwoArgumentOverloadRejectsMissingRequiredMetadata(
        LaunchStatus status,
        bool expectsOutOfRangeException,
        string expectedParameterName)
    {
        ArgumentException exception = expectsOutOfRangeException
            ? Assert.Throws<ArgumentOutOfRangeException>(
                () => new LaunchResult(status, "Message."))
            : Assert.Throws<ArgumentException>(
                () => new LaunchResult(status, "Message."));

        Assert.Equal(expectedParameterName, exception.ParamName);
    }

    public static IEnumerable<object?[]> ValidLaunchResultStates()
    {
        var confirmedAtUtc = new DateTimeOffset(
            2026,
            11,
            28,
            0,
            0,
            0,
            TimeSpan.Zero);

        yield return
        [
            LaunchStatus.Started, 4242, null, "Started.", confirmedAtUtc
        ];
        yield return
        [
            LaunchStatus.ActivatedExisting, null, null, "Activated.", confirmedAtUtc
        ];
        yield return
        [
            LaunchStatus.AcceptedUnconfirmed, null, null, "Accepted.", null
        ];
        yield return
        [
            LaunchStatus.TargetMissing, null, null, "Missing.", null
        ];
        yield return
        [
            LaunchStatus.AccessDenied, null, 5, "Denied.", null
        ];
        yield return
        [
            LaunchStatus.ElevationRequired, null, 740, "Elevation.", null
        ];
        yield return
        [
            LaunchStatus.LaunchRejected, null, null, "Rejected.", null
        ];
        yield return
        [
            LaunchStatus.LaunchRejected, null, 87, "Rejected.", null
        ];
        yield return
        [
            LaunchStatus.Unconfirmed, null, null, "Unconfirmed.", null
        ];
    }

    public static IEnumerable<object?[]> InvalidLaunchResultStates()
    {
        var confirmedAtUtc = new DateTimeOffset(
            2026,
            11,
            28,
            0,
            0,
            0,
            TimeSpan.Zero);

        yield return
        [
            LaunchStatus.Started, null, null, "Started.", confirmedAtUtc,
            true, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.Started, 0, null, "Started.", confirmedAtUtc,
            true, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.Started, -1, null, "Started.", confirmedAtUtc,
            true, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.Started, 4242, null, "Started.", null,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.Started, 4242, 5, "Started.", confirmedAtUtc,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.ActivatedExisting, 4242, null, "Activated.", confirmedAtUtc,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.ActivatedExisting, null, 87, "Activated.", confirmedAtUtc,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.ActivatedExisting, null, null, "Activated.", null,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.AcceptedUnconfirmed, 4242, null, "Accepted.", null,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.AcceptedUnconfirmed, null, 87, "Accepted.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.AcceptedUnconfirmed, null, null, "Accepted.", confirmedAtUtc,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.TargetMissing, 4242, null, "Missing.", null,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.TargetMissing, null, 87, "Missing.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.TargetMissing, null, null, "Missing.", confirmedAtUtc,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.AccessDenied, null, null, "Denied.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.AccessDenied, null, 87, "Denied.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.AccessDenied, 4242, 5, "Denied.", null,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.AccessDenied, null, 5, "Denied.", confirmedAtUtc,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.ElevationRequired, null, null, "Elevation.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.ElevationRequired, null, 87, "Elevation.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.ElevationRequired, 4242, 740, "Elevation.", null,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.ElevationRequired, null, 740, "Elevation.", confirmedAtUtc,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.LaunchRejected, 4242, 87, "Rejected.", null,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.LaunchRejected, null, 87, "Rejected.", confirmedAtUtc,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            LaunchStatus.LaunchRejected, null, 5, "Rejected.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.LaunchRejected, null, 740, "Rejected.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.Unconfirmed, 4242, null, "Unconfirmed.", null,
            false, nameof(LaunchResult.ProcessId)
        ];
        yield return
        [
            LaunchStatus.Unconfirmed, null, 87, "Unconfirmed.", null,
            false, nameof(LaunchResult.NativeErrorCode)
        ];
        yield return
        [
            LaunchStatus.Unconfirmed, null, null, "Unconfirmed.", confirmedAtUtc,
            false, nameof(LaunchResult.ConfirmedAtUtc)
        ];
        yield return
        [
            (LaunchStatus)999, null, null, "Invalid.", null,
            true, nameof(LaunchResult.Status)
        ];
    }
}
