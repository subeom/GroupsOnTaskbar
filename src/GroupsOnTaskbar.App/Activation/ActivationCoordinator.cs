using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using GroupsOnTaskbar.Core.Activation;
using Microsoft.UI.Dispatching;

namespace GroupsOnTaskbar.App.Activation;

public static class ActivationCoordinator
{
    private static readonly object SyncRoot = new();
    private static SameUserActivationSignal? _activationSignal;
    private static CancellationTokenSource? _activationListenerCancellation;
    private static Task? _activationListenerTask;
    private static bool _isActivationHandlerRegistered;

    public static bool RedirectToMainInstance()
    {
        lock (SyncRoot)
        {
            if (_activationSignal is not null)
            {
                throw new InvalidOperationException("The activation signal has already been initialized.");
            }

            _activationSignal = SameUserActivationSignal.Acquire(CreateInstanceName());

            if (_activationSignal.IsOwner)
            {
                return false;
            }

            try
            {
                _activationSignal.TryNotifyOwner();
            }
            finally
            {
                _activationSignal.Dispose();
                _activationSignal = null;
            }

            return true;
        }
    }

    public static void RegisterActivationHandler(Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        var dispatcherQueue = DispatcherQueue.GetForCurrentThread()
            ?? throw new InvalidOperationException("A UI DispatcherQueue is required to register the activation handler.");

        lock (SyncRoot)
        {
            if (_isActivationHandlerRegistered)
            {
                return;
            }

            var activationSignal = _activationSignal
                ?? throw new InvalidOperationException("The primary activation signal is not initialized.");

            if (!activationSignal.IsOwner)
            {
                throw new InvalidOperationException("The activation handler requires the primary instance.");
            }

            var cancellation = new CancellationTokenSource();
            _activationListenerCancellation = cancellation;
            _activationListenerTask = Task.Run(() =>
            {
                while (!cancellation.IsCancellationRequested)
                {
                    if (activationSignal.WaitForActivation(250, cancellation.Token))
                    {
                        dispatcherQueue.TryEnqueue(() => handler());
                    }
                }
            }, cancellation.Token);
            _isActivationHandlerRegistered = true;
        }
    }

    public static void Shutdown()
    {
        CancellationTokenSource? cancellation;
        Task? listenerTask;
        SameUserActivationSignal? activationSignal;

        lock (SyncRoot)
        {
            cancellation = _activationListenerCancellation;
            listenerTask = _activationListenerTask;
            activationSignal = _activationSignal;
            _activationListenerCancellation = null;
            _activationListenerTask = null;
            _activationSignal = null;
            _isActivationHandlerRegistered = false;
        }

        cancellation?.Cancel();

        try
        {
            listenerTask?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }

        cancellation?.Dispose();
        activationSignal?.Dispose();
    }

    private static string CreateInstanceName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var userIdentifier = identity.User?.Value
            ?? throw new InvalidOperationException("The current Windows user has no security identifier.");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(userIdentifier));
        return $"GroupsOnTaskbar.Main.{Convert.ToHexStringLower(digest)}";
    }
}
