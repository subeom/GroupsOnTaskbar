using System.Collections.Concurrent;
using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.App.Activation;

public static class AppRuntimeContext
{
    public const int MaxPendingActivations = 32;

    private static readonly object StateGate = new();
    private static readonly SemaphoreSlim DispatchGate = new(1, 1);
    private static readonly ConcurrentQueue<ActivationRequest> PendingActivations = new();
    private static Func<ActivationRequest, Task<ActivationResponse>>? _handler;
    private static SingleInstanceClaim? _claim;
    private static NamedPipeActivationBroker? _broker;

    public static CommandLineOptions Options { get; set; } =
        CommandLineOptions.Parse([]);

    public static async Task<int> SetActivationHandlerAsync(
        Func<ActivationRequest, Task<ActivationResponse>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        await DispatchGate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<ActivationRequest> pending;
            lock (StateGate)
            {
                if (_handler is not null)
                {
                    throw new InvalidOperationException(
                        "The activation handler is already registered.");
                }

                _handler = handler;
                pending = new List<ActivationRequest>();
                while (PendingActivations.TryDequeue(out var request))
                {
                    pending.Add(request);
                }
            }

            foreach (var request in pending)
            {
                await InvokeHandlerAsync(
                    handler,
                    request).ConfigureAwait(false);
            }

            return pending.Count;
        }
        finally
        {
            DispatchGate.Release();
        }
    }

    public static Task<ActivationResponse> DispatchAsync(
        ActivationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        Func<ActivationRequest, Task<ActivationResponse>>? handler;
        lock (StateGate)
        {
            handler = _handler;
            if (handler is null)
            {
                if (PendingActivations.Count >= MaxPendingActivations)
                {
                    return Task.FromResult(
                        ActivationResponse.Rejected(
                            request.ActivationId,
                            "The activation queue is full."));
                }

                PendingActivations.Enqueue(request);
                return Task.FromResult(
                    ActivationResponse.Acknowledged(request.ActivationId));
            }
        }

        return DispatchWithGateAsync(handler, request);
    }

    public static void AttachOwnedRuntime(
        SingleInstanceClaim claim,
        NamedPipeActivationBroker broker)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(broker);

        lock (StateGate)
        {
            if (_claim is not null || _broker is not null)
            {
                throw new InvalidOperationException(
                    "The owned runtime is already attached.");
            }

            _claim = claim;
            _broker = broker;
        }
    }

    public static void DetachOwnedRuntime(
        SingleInstanceClaim claim,
        NamedPipeActivationBroker broker)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(broker);

        lock (StateGate)
        {
            if (!ReferenceEquals(_claim, claim)
                || !ReferenceEquals(_broker, broker))
            {
                throw new InvalidOperationException(
                    "The owned runtime does not match the attached runtime.");
            }

            _claim = null;
            _broker = null;
        }
    }

    private static async Task<ActivationResponse> DispatchWithGateAsync(
        Func<ActivationRequest, Task<ActivationResponse>> handler,
        ActivationRequest request)
    {
        await DispatchGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await InvokeHandlerAsync(
                handler,
                request).ConfigureAwait(false);
        }
        finally
        {
            DispatchGate.Release();
        }
    }

    private static async Task<ActivationResponse> InvokeHandlerAsync(
        Func<ActivationRequest, Task<ActivationResponse>> handler,
        ActivationRequest request)
    {
        try
        {
            return await handler(request).ConfigureAwait(false)
                ?? ActivationResponse.Rejected(
                    request.ActivationId,
                    "The activation handler returned no response.");
        }
        catch (Exception)
        {
            return ActivationResponse.Rejected(
                request.ActivationId,
                "The activation handler failed.");
        }
    }
}
