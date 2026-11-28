using System.Collections.Concurrent;
using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.App.Activation;

public static class AppRuntimeContext
{
    public const int MaxPendingActivations = 32;
    private const int MaxRetainedActivations = 1024;

    private static readonly TimeSpan CompletedActivationRetention =
        TimeSpan.FromMinutes(5);
    private static readonly object StateGate = new();
    private static readonly SemaphoreSlim DispatchGate = new(1, 1);
    private static readonly ConcurrentQueue<ActivationRequest> PendingActivations = new();
    private static readonly Dictionary<Guid, ActivationDispatchEntry>
        ActivationDispatches = new();
    private static Func<
        ActivationRequest,
        CancellationToken,
        Task<ActivationResponse>>? _handler;
    private static int _pendingActivationCount;
    private static SingleInstanceClaim? _claim;
    private static NamedPipeActivationBroker? _broker;

    public static CommandLineOptions Options { get; set; } =
        CommandLineOptions.Parse([]);

    public static async Task<int> SetActivationHandlerAsync(
        Func<
            ActivationRequest,
            CancellationToken,
            Task<ActivationResponse>> handler,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(handler);
        cancellationToken.ThrowIfCancellationRequested();
        await DispatchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            List<ActivationDispatchEntry> pending;
            lock (StateGate)
            {
                if (_handler is not null)
                {
                    throw new InvalidOperationException(
                        "The activation handler is already registered.");
                }

                _handler = handler;
                pending = new List<ActivationDispatchEntry>();
                while (PendingActivations.TryDequeue(out var request))
                {
                    if (ActivationDispatches.TryGetValue(
                        request.ActivationId,
                        out var dispatch)
                        && dispatch.IsPending)
                    {
                        pending.Add(dispatch);
                    }
                }
            }

            foreach (var dispatch in pending)
            {
                try
                {
                    await InvokeHandlerAsync(
                        handler,
                        dispatch.Request,
                        dispatch.CancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    lock (StateGate)
                    {
                        dispatch.IsPending = false;
                        dispatch.CompletedAtUtc = DateTimeOffset.UtcNow;
                        _pendingActivationCount--;
                    }
                }
            }

            return pending.Count;
        }
        finally
        {
            DispatchGate.Release();
        }
    }

    public static Task<ActivationResponse> DispatchAsync(
        ActivationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        ActivationDispatchEntry? entry = null;
        Task<ActivationResponse>? queueFullResponse = null;
        lock (StateGate)
        {
            PruneExpiredActivationsUnsafe(DateTimeOffset.UtcNow);
            if (ActivationDispatches.TryGetValue(
                request.ActivationId,
                out var existing))
            {
                entry = existing;
            }
            else if (_handler is null)
            {
                if (_pendingActivationCount >= MaxPendingActivations)
                {
                    queueFullResponse = Task.FromResult(
                        ActivationResponse.Rejected(
                            request.ActivationId,
                            "The activation queue is full."));
                }
                else
                {
                    entry = ActivationDispatchEntry.Pending(
                        request,
                        cancellationToken);
                    ActivationDispatches.Add(request.ActivationId, entry);
                    PendingActivations.Enqueue(request);
                    _pendingActivationCount++;
                }
            }
            else
            {
                PruneCompletedActivationsUnsafe();
                if (ActivationDispatches.Count >= MaxRetainedActivations)
                {
                    queueFullResponse = Task.FromResult(
                        ActivationResponse.Rejected(
                            request.ActivationId,
                            "The activation dispatcher is busy."));
                }
                else
                {
                    entry = ActivationDispatchEntry.Dispatching(
                        request,
                        _handler,
                        cancellationToken);
                    ActivationDispatches.Add(request.ActivationId, entry);
                }
            }
        }

        return queueFullResponse
            ?? entry!.GetResponseTask();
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
        Func<
            ActivationRequest,
            CancellationToken,
            Task<ActivationResponse>> handler,
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await DispatchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await InvokeHandlerAsync(
                handler,
                request,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            DispatchGate.Release();
        }
    }

    private static async Task<ActivationResponse> InvokeHandlerAsync(
        Func<
            ActivationRequest,
            CancellationToken,
            Task<ActivationResponse>> handler,
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await handler(
                request,
                cancellationToken).ConfigureAwait(false)
                ?? ActivationResponse.Rejected(
                    request.ActivationId,
                    "The activation handler returned no response.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return ActivationResponse.Rejected(
                request.ActivationId,
                "The activation handler failed.");
        }
    }

    private static async Task<ActivationResponse> CompleteDispatchAsync(
        ActivationDispatchEntry entry,
        Func<
            ActivationRequest,
            CancellationToken,
            Task<ActivationResponse>> handler,
        ActivationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await DispatchWithGateAsync(
                handler,
                request,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (StateGate)
            {
                entry.CompletedAtUtc = DateTimeOffset.UtcNow;
            }
        }
    }

    private static void PruneExpiredActivationsUnsafe(
        DateTimeOffset utcNow)
    {
        var expirationThreshold = utcNow - CompletedActivationRetention;
        foreach (var (activationId, entry) in ActivationDispatches
            .Where(item =>
                !item.Value.IsPending
                && item.Value.CompletedAtUtc <= expirationThreshold)
            .ToArray())
        {
            ActivationDispatches.Remove(activationId);
        }
    }

    private static void PruneCompletedActivationsUnsafe()
    {
        while (ActivationDispatches.Count >= MaxRetainedActivations)
        {
            var oldest = ActivationDispatches
                .Where(item =>
                    !item.Value.IsPending
                    && item.Value.CompletedAtUtc is not null)
                .OrderBy(item => item.Value.CompletedAtUtc)
                .FirstOrDefault();
            if (oldest.Key == Guid.Empty)
            {
                break;
            }

            ActivationDispatches.Remove(oldest.Key);
        }
    }

    private sealed class ActivationDispatchEntry
    {
        private readonly Lazy<Task<ActivationResponse>> _responseTask;

        private ActivationDispatchEntry(
            ActivationRequest request,
            CancellationToken cancellationToken,
            bool isPending,
            Lazy<Task<ActivationResponse>> responseTask)
        {
            Request = request;
            CancellationToken = cancellationToken;
            IsPending = isPending;
            _responseTask = responseTask;
        }

        public ActivationRequest Request { get; }
        public CancellationToken CancellationToken { get; }
        public bool IsPending { get; set; }
        public DateTimeOffset? CompletedAtUtc { get; set; }

        public static ActivationDispatchEntry Pending(
            ActivationRequest request,
            CancellationToken cancellationToken)
        {
            var response = Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
            return new ActivationDispatchEntry(
                request,
                cancellationToken,
                isPending: true,
                new Lazy<Task<ActivationResponse>>(() => response));
        }

        public static ActivationDispatchEntry Dispatching(
            ActivationRequest request,
            Func<
                ActivationRequest,
                CancellationToken,
                Task<ActivationResponse>> handler,
            CancellationToken cancellationToken)
        {
            ActivationDispatchEntry? entry = null;
            var responseTask = new Lazy<Task<ActivationResponse>>(
                () => CompleteDispatchAsync(
                    entry!,
                    handler,
                    request,
                    cancellationToken),
                LazyThreadSafetyMode.ExecutionAndPublication);
            entry = new ActivationDispatchEntry(
                request,
                cancellationToken,
                isPending: false,
                responseTask);
            return entry;
        }

        public Task<ActivationResponse> GetResponseTask()
            => _responseTask.Value;
    }
}
