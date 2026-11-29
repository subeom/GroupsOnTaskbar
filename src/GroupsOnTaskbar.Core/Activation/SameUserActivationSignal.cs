using System.Runtime.Versioning;

namespace GroupsOnTaskbar.Core.Activation;

[SupportedOSPlatform("windows")]
public sealed class SameUserActivationSignal : IDisposable
{
    public const int MaximumPendingActivations = 1024;

    private readonly Mutex _ownerMutex;
    private readonly Semaphore? _activationSemaphore;
    private bool _disposed;

    private SameUserActivationSignal(
        Mutex ownerMutex,
        Semaphore? activationSemaphore,
        bool isOwner)
    {
        _ownerMutex = ownerMutex;
        _activationSemaphore = activationSemaphore;
        IsOwner = isOwner;
    }

    public bool IsOwner { get; }

    public static SameUserActivationSignal Acquire(string instanceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceName);

        var ownerMutexName = $@"Local\{instanceName}.owner";
        var activationSemaphoreName = $@"Local\{instanceName}.activation";
        var ownerMutex = new Mutex(initiallyOwned: false, ownerMutexName, out _);

        try
        {
            if (TryAcquireOwner(ownerMutex))
            {
                var activationSemaphore = new Semaphore(
                    initialCount: 0,
                    maximumCount: MaximumPendingActivations,
                    activationSemaphoreName,
                    out _);

                return new SameUserActivationSignal(ownerMutex, activationSemaphore, isOwner: true);
            }

            var deadline = Environment.TickCount64 + 2_000;
            while (true)
            {
                try
                {
                    var activationSemaphore = Semaphore.OpenExisting(activationSemaphoreName);
                    return new SameUserActivationSignal(ownerMutex, activationSemaphore, isOwner: false);
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    if (Environment.TickCount64 >= deadline)
                    {
                        ownerMutex.Dispose();
                        throw;
                    }

                    Thread.Sleep(10);
                }
            }
        }
        catch
        {
            ownerMutex.Dispose();
            throw;
        }
    }

    public bool TryNotifyOwner()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsOwner)
        {
            throw new InvalidOperationException("The owner cannot notify itself.");
        }

        try
        {
            _activationSemaphore!.Release();
            return true;
        }
        catch (SemaphoreFullException)
        {
            return false;
        }
    }

    public bool WaitForActivation(int millisecondsTimeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!IsOwner)
        {
            throw new InvalidOperationException("Only the owner can wait for activations.");
        }

        if (millisecondsTimeout < Timeout.Infinite)
        {
            throw new ArgumentOutOfRangeException(nameof(millisecondsTimeout));
        }

        if (!cancellationToken.CanBeCanceled)
        {
            return _activationSemaphore!.WaitOne(millisecondsTimeout);
        }

        var waitResult = WaitHandle.WaitAny(
            [_activationSemaphore!, cancellationToken.WaitHandle],
            millisecondsTimeout);

        cancellationToken.ThrowIfCancellationRequested();
        return waitResult == 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activationSemaphore?.Dispose();

        if (IsOwner)
        {
            _ownerMutex.ReleaseMutex();
        }

        _ownerMutex.Dispose();
        GC.SuppressFinalize(this);
    }

    private static bool TryAcquireOwner(Mutex ownerMutex)
    {
        try
        {
            return ownerMutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }
}
