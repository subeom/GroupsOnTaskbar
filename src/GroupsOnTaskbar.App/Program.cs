using System.ComponentModel;
using System.Security.Principal;
using GroupsOnTaskbar.App.Activation;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Activation;
using GroupsOnTaskbar.Core.Logging;

namespace GroupsOnTaskbar_App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        var options = CommandLineOptions.Parse(arguments);
        if (!options.IsValid)
        {
            return 87;
        }

        AppRuntimeContext.Options = options;
        var appUserModelId = options.Mode == ApplicationMode.EntryHost
            ? GroupAumid.For(options.GroupId!.Value)
            : GroupAumid.Manager;
        NativeMethods.SetCurrentProcessExplicitAppUserModelId(appUserModelId);

        var sid = GetCurrentUserSid();
        var claim = SingleInstanceClaim.TryAcquireAsync(
            options.Mode == ApplicationMode.EntryHost
                ? BrokerIdentity.GroupMutexName(sid, options.GroupId!.Value)
                : BrokerIdentity.ManagerMutexName(sid)).GetAwaiter().GetResult();
        if (claim is null)
        {
            return ForwardActivationOrFail(options, sid);
        }

        var broker = new NamedPipeActivationBroker(
            sid,
            options.GroupId);
        broker.RequestReceived += AppRuntimeContext.DispatchAsync;
        AppRuntimeContext.AttachOwnedRuntime(claim, broker);
        try
        {
            broker.StartAsync(CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            WinRT.ComWrappersSupport.InitializeComWrappers();
            XamlGeneratedProgram.XamlGeneratedMain();
            return 0;
        }
        finally
        {
            broker.RequestReceived -= AppRuntimeContext.DispatchAsync;
            try
            {
                broker.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            finally
            {
                try
                {
                    claim.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
                finally
                {
                    AppRuntimeContext.DetachOwnedRuntime(claim, broker);
                }
            }
        }
    }

    private static int ForwardActivationOrFail(
        CommandLineOptions options,
        string sid)
    {
        int cursorX = 0;
        int cursorY = 0;
        try
        {
            var cursor = NativeMethods.GetCursorPosition();
            cursorX = cursor.X;
            cursorY = cursor.Y;
        }
        catch (Win32Exception)
        {
        }

        var request = new ActivationRequest(
            BrokerProtocol.CurrentVersion,
            Guid.NewGuid(),
            options.GroupId,
            ActivationCommand.Toggle,
            ActivationSource.NewProcess,
            CursorX: cursorX,
            CursorY: cursorY,
            TargetDisplayId: null,
            SentAtUtc: DateTimeOffset.UtcNow);
        var response = NamedPipeActivationBroker.SendAsync(
            sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None).GetAwaiter().GetResult();
        if (response.Kind == ActivationResponseKind.Acknowledged
            && response.ActivationId == request.ActivationId)
        {
            return 0;
        }

        var logger = new LocalFileLogger(GetUnpackagedDataRoot());
        logger.WriteAsync(
            "ActivationBroker",
            $"Activation forwarding was rejected: {response.Error ?? "unknown error"}")
            .GetAwaiter()
            .GetResult();
        return 100;
    }

    private static string GetCurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value
            ?? throw new InvalidOperationException(
                "The current Windows user SID is unavailable.");
    }

    private static string GetUnpackagedDataRoot()
    {
        var localApplicationData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new InvalidOperationException(
                "The local application data folder is unavailable.");
        }

        return Path.Combine(localApplicationData, "GroupsOnTaskbar");
    }
}
