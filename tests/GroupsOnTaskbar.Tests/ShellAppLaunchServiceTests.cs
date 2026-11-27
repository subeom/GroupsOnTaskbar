using System.ComponentModel;
using GroupsOnTaskbar.Core.Launch;
using GroupsOnTaskbar.Core.Models;

namespace GroupsOnTaskbar.Tests;

public sealed class ShellAppLaunchServiceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void StartedReceiptFactory_WhenProcessIdIsNotPositive_Throws(int processId)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => ShellExecutionReceipt.Started(processId));

        Assert.Equal("processId", exception.ParamName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void StartedReceiptConstructor_WhenProcessIdIsNotPositive_Throws(int? processId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ShellExecutionReceipt(
                ShellExecutionStatus.Started,
                processId));
    }

    [Theory]
    [InlineData(ShellExecutionStatus.ActivatedExisting)]
    [InlineData(ShellExecutionStatus.AcceptedUnconfirmed)]
    [InlineData(ShellExecutionStatus.Rejected)]
    public void ReceiptConstructor_WhenNonStartedStatusHasProcessId_Throws(
        ShellExecutionStatus status)
    {
        Assert.Throws<ArgumentException>(
            () => new ShellExecutionReceipt(status, 4242));
    }

    [Fact]
    public void ReceiptFactories_EncodeConfirmedAndUnconfirmedStatesWithoutProcessIds()
    {
        Assert.Equal(
            new ShellExecutionReceipt(ShellExecutionStatus.ActivatedExisting),
            ShellExecutionReceipt.ActivatedExisting());
        Assert.Equal(
            new ShellExecutionReceipt(ShellExecutionStatus.AcceptedUnconfirmed),
            ShellExecutionReceipt.AcceptedUnconfirmed());
    }

    [Fact]
    public async Task LaunchAsync_WhenTargetPathIsRelative_ReturnsLaunchRejectedWithoutInvokingExecutor()
    {
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, "Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.LaunchRejected,
                userMessage: "This shortcut is not a supported .exe or .lnk target."),
            result);
        Assert.Empty(shellExecutor.Calls);
    }

    [Fact]
    public void Launch_WhenTargetPathIsAbsolute_ReturnsSameResultForLegacyStringCall()
    {
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = service.Launch(@"C:\Apps\Paint.exe");

        Assert.Equal(LaunchStatus.Started, result.Status);
        Assert.Equal(4242, result.ProcessId);
        Assert.Equal([@"C:\Apps\Paint.exe"], shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_WhenTargetExtensionIsUnsupported_ReturnsLaunchRejectedWithoutInvokingExecutor()
    {
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.cmd"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.LaunchRejected,
                userMessage: "This shortcut is not a supported .exe or .lnk target."),
            result);
        Assert.Empty(shellExecutor.Calls);
    }

    [Theory]
    [InlineData(WindowsTargetKind.PackagedApplication)]
    [InlineData((WindowsTargetKind)99)]
    public async Task LaunchAsync_WhenBindingKindIsUnsupported_ReturnsLaunchRejectedWithoutInvokingExecutor(
        WindowsTargetKind kind)
    {
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(kind, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(LaunchStatus.LaunchRejected, result.Status);
        Assert.Empty(shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_WhenPathDoesNotMatchBindingKind_ReturnsLaunchRejected()
    {
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.ShellLink, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(LaunchStatus.LaunchRejected, result.Status);
        Assert.Empty(shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_WhenTargetFileDoesNotExist_ReturnsTargetMissing()
    {
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(shellExecutor, _ => false);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.TargetMissing,
                userMessage: "The shortcut target no longer exists."),
            result);
        Assert.Empty(shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_WhenTokenIsAlreadyCancelled_ThrowsBeforeValidation()
    {
        var shellExecutor = new RecordingShellExecutor();
        var fileExistenceWasChecked = false;
        var service = new ShellAppLaunchService(
            shellExecutor,
            _ =>
            {
                fileExistenceWasChecked = true;
                return true;
            });
        using var cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.LaunchAsync(
                Binding(WindowsTargetKind.Executable, "Paint.exe"),
                cancellationTokenSource.Token));

        Assert.False(fileExistenceWasChecked);
        Assert.Empty(shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_WhenFileExistenceCheckCancelsToken_DoesNotExecute()
    {
        var shellExecutor = new RecordingShellExecutor();
        using var cancellationTokenSource = new CancellationTokenSource();
        var service = new ShellAppLaunchService(
            shellExecutor,
            _ =>
            {
                cancellationTokenSource.Cancel();
                return true;
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.LaunchAsync(
                Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
                cancellationTokenSource.Token));

        Assert.Empty(shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_NormalizesBindingPathBeforeExistenceCheckAndExecution()
    {
        string? checkedPath = null;
        var shellExecutor = new RecordingShellExecutor();
        var service = new ShellAppLaunchService(
            shellExecutor,
            path =>
            {
                checkedPath = path;
                return true;
            });

        await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Tools\..\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(@"C:\Apps\Paint.exe", checkedPath);
        Assert.Equal([@"C:\Apps\Paint.exe"], shellExecutor.Calls);
    }

    [Fact]
    public async Task LaunchAsync_WhenReceiptIsStarted_ReturnsProcessIdAndConfirmation()
    {
        var startedAt = DateTimeOffset.UtcNow;
        var shellExecutor = new RecordingShellExecutor
        {
            Receipt = ShellExecutionReceipt.Started(321)
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(LaunchStatus.Started, result.Status);
        Assert.Equal(321, result.ProcessId);
        Assert.Null(result.NativeErrorCode);
        Assert.Null(result.UserMessage);
        Assert.NotNull(result.ConfirmedAtUtc);
        Assert.InRange(result.ConfirmedAtUtc!.Value, startedAt, DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task LaunchAsync_WhenReceiptActivatedExisting_ReturnsConfirmedResultWithoutProcessId()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            Receipt = ShellExecutionReceipt.ActivatedExisting()
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(LaunchStatus.ActivatedExisting, result.Status);
        Assert.Null(result.ProcessId);
        Assert.NotNull(result.ConfirmedAtUtc);
    }

    [Fact]
    public async Task LaunchAsync_WhenReceiptAcceptedUnconfirmed_ReturnsUnconfirmedResult()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            Receipt = ShellExecutionReceipt.AcceptedUnconfirmed()
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(LaunchStatus.AcceptedUnconfirmed, result.Status);
        Assert.Null(result.ProcessId);
        Assert.Null(result.ConfirmedAtUtc);
    }

    [Fact]
    public async Task LaunchAsync_WhenReceiptIsMissing_ReturnsUnconfirmed()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            Receipt = null
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(LaunchStatus.Unconfirmed, result.Status);
        Assert.Null(result.ProcessId);
        Assert.Null(result.ConfirmedAtUtc);
    }

    [Theory]
    [InlineData(5, LaunchStatus.AccessDenied, "Windows denied access to this shortcut.")]
    [InlineData(740, LaunchStatus.ElevationRequired, "Windows requires elevation to start this shortcut.")]
    [InlineData(87, LaunchStatus.LaunchRejected, "Windows could not start this shortcut.")]
    public async Task LaunchAsync_WhenReceiptIsRejected_MapsNativeErrorCode(
        int nativeErrorCode,
        LaunchStatus expectedStatus,
        string expectedMessage)
    {
        var shellExecutor = new RecordingShellExecutor
        {
            Receipt = new ShellExecutionReceipt(
                ShellExecutionStatus.Rejected,
                null,
                nativeErrorCode)
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                expectedStatus,
                nativeErrorCode,
                expectedMessage),
            result);
    }

    [Fact]
    public async Task LaunchAsync_WhenShellExecutionThrowsUnauthorizedAccessException_ReturnsAccessDenied()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            ExceptionToThrow = new UnauthorizedAccessException("Denied.")
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.AccessDenied,
                5,
                "Windows denied access to this shortcut."),
            result);
    }

    [Fact]
    public async Task LaunchAsync_WhenShellExecutionThrowsWin32ExceptionWithErrorCodeFive_ReturnsAccessDenied()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            ExceptionToThrow = new Win32Exception(5)
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.AccessDenied,
                5,
                "Windows denied access to this shortcut."),
            result);
    }

    [Fact]
    public async Task LaunchAsync_WhenShellExecutionRequiresElevation_ReturnsElevationRequired()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            ExceptionToThrow = new Win32Exception(740)
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.ElevationRequired,
                740,
                "Windows requires elevation to start this shortcut."),
            result);
    }

    [Fact]
    public async Task LaunchAsync_WhenShellExecutionThrowsOtherWin32Exception_ReturnsLaunchRejected()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            ExceptionToThrow = new Win32Exception(2)
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        var result = await service.LaunchAsync(
            Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
            CancellationToken.None);

        Assert.Equal(
            LaunchResultOf(
                LaunchStatus.LaunchRejected,
                2,
                "Windows could not start this shortcut."),
            result);
    }

    [Fact]
    public async Task LaunchAsync_WhenShellExecutionThrowsUnexpectedException_DoesNotReportSuccess()
    {
        var shellExecutor = new RecordingShellExecutor
        {
            ExceptionToThrow = new InvalidOperationException("Unexpected.")
        };
        var service = new ShellAppLaunchService(shellExecutor, _ => true);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.LaunchAsync(
                Binding(WindowsTargetKind.Executable, @"C:\Apps\Paint.exe"),
                CancellationToken.None));
    }

    private static WindowsTargetBinding Binding(WindowsTargetKind kind, string path)
        => new(kind, path, null, null);

    private static LaunchResult LaunchResultOf(
        LaunchStatus status,
        int? nativeErrorCode = null,
        string? userMessage = null,
        int? processId = null,
        DateTimeOffset? confirmedAtUtc = null)
        => new(
            status,
            ProcessId: processId,
            NativeErrorCode: status switch
            {
                LaunchStatus.AccessDenied => 5,
                LaunchStatus.ElevationRequired => 740,
                _ => nativeErrorCode
            },
            UserMessage: userMessage,
            ConfirmedAtUtc: status is LaunchStatus.Started
                    or LaunchStatus.ActivatedExisting
                ? confirmedAtUtc ?? DateTimeOffset.UtcNow
                : confirmedAtUtc);
}
