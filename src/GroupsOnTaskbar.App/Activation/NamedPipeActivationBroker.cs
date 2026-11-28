using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.App.Activation;

public sealed class NamedPipeActivationBroker : IAsyncDisposable
{
    public const int MaxFramePayloadBytes = 32 * 1024;

    private const int MaxRetainedDispatches = 1024;
    private static readonly TimeSpan ConnectionLifetime =
        TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CompletedDispatchRetention =
        TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TrailingDataProbeTimeout =
        TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan MaximumFutureSkew =
        TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly object _dispatchGate = new();
    private readonly Dictionary<Guid, DispatchEntry> _dispatches = new();
    private readonly string _sid;
    private readonly Guid? _groupId;
    private readonly string _pipeName;
    private CancellationTokenSource? _lifetimeCancellation;
    private Task? _serverLoop;
    private Task? _stopTask;
    private bool _started;
    private bool _disposed;

    public NamedPipeActivationBroker(string sid, Guid? groupId)
    {
        _sid = BrokerIdentity.ValidateSid(sid);
        _groupId = groupId;
        _pipeName = groupId is null
            ? BrokerIdentity.ManagerPipeName(_sid)
            : BrokerIdentity.GroupPipeName(_sid, groupId.Value);
    }

    public event Func<
        ActivationRequest,
        CancellationToken,
        Task<ActivationResponse>>? RequestReceived;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                return Task.CompletedTask;
            }

            _started = true;
            _lifetimeCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            try
            {
                var server = CreateServer();
                _serverLoop = RunServerLoopAsync(
                    server,
                    _lifetimeCancellation.Token);
                return Task.CompletedTask;
            }
            catch
            {
                _lifetimeCancellation.Dispose();
                _lifetimeCancellation = null;
                _started = false;
                throw;
            }
        }
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            if (_stopTask is not null)
            {
                return _stopTask;
            }

            if (!_started || _serverLoop is null)
            {
                return Task.CompletedTask;
            }

            _lifetimeCancellation?.Cancel();
            _stopTask = StopCoreAsync(
                _serverLoop,
                _lifetimeCancellation);
            return _stopTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task stopTask;
        lock (_gate)
        {
            if (_disposed)
            {
                stopTask = _stopTask ?? Task.CompletedTask;
            }
            else
            {
                _disposed = true;
                stopTask = StopAsyncUnsafe();
            }
        }

        await stopTask.ConfigureAwait(false);
    }

    public static async Task<ActivationResponse> SendAsync(
        string sid,
        ActivationRequest request,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sid);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                "A positive timeout is required.");
        }

        var pipeName = request.GroupId is null
            ? BrokerIdentity.ManagerPipeName(sid)
            : BrokerIdentity.GroupPipeName(sid, request.GroupId.Value);
        var requestPayload = JsonSerializer.SerializeToUtf8Bytes(
            request,
            ActivationMessageJsonContext.Default.ActivationRequest);
        if (requestPayload.Length > MaxFramePayloadBytes)
        {
            return ActivationResponse.Rejected(
                request.ActivationId,
                "The activation request exceeds the frame limit.");
        }

        var requestFrame = WithNewline(requestPayload);
        using var totalTimeout =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        totalTimeout.CancelAfter(timeout);
        var stopwatch = Stopwatch.StartNew();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var remaining = timeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            var attemptTimeout = attempt == 0
                ? TimeSpan.FromTicks(remaining.Ticks / 2)
                : remaining;
            if (attemptTimeout <= TimeSpan.Zero)
            {
                break;
            }

            using var attemptCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    totalTimeout.Token);
            attemptCancellation.CancelAfter(attemptTimeout);
            try
            {
                return await SendAttemptAsync(
                    pipeName,
                    request.ActivationId,
                    requestFrame,
                    attemptCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
                when (totalTimeout.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
            }
            catch (TimeoutException)
            {
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (InvalidDataException)
            {
            }
            catch (JsonException)
            {
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return ActivationResponse.Rejected(
            request.ActivationId,
            "The activation broker did not acknowledge the request.");
    }

    private async Task RunServerLoopAsync(
        NamedPipeServerStream firstServer,
        CancellationToken cancellationToken)
    {
        var server = firstServer;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await server.WaitForConnectionAsync(
                        cancellationToken).ConfigureAwait(false);
                    using var connectionCancellation =
                        CancellationTokenSource.CreateLinkedTokenSource(
                            cancellationToken);
                    connectionCancellation.CancelAfter(ConnectionLifetime);
                    await ProcessConnectionAsync(
                        server,
                        connectionCancellation.Token,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (OperationCanceledException)
                {
                }
                catch (IOException)
                {
                }
                catch (ObjectDisposedException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                finally
                {
                    server.Dispose();
                }

                if (!cancellationToken.IsCancellationRequested)
                {
                    server = CreateServer();
                }
            }
        }
        finally
        {
            server.Dispose();
        }
    }

    private async Task ProcessConnectionAsync(
        NamedPipeServerStream server,
        CancellationToken connectionCancellationToken,
        CancellationToken brokerCancellationToken)
    {
        ActivationResponse response;
        var frame = await ReadFrameAsync(
            server,
            connectionCancellationToken).ConfigureAwait(false);
        if (frame.Error is not null)
        {
            response = ActivationResponse.Rejected(Guid.Empty, frame.Error);
        }
        else
        {
            ActivationRequest? request;
            try
            {
                request = JsonSerializer.Deserialize(
                    frame.Payload,
                    ActivationMessageJsonContext.Default.ActivationRequest);
            }
            catch (JsonException)
            {
                request = null;
            }

            if (request is null)
            {
                response = ActivationResponse.Rejected(
                    Guid.Empty,
                    "The activation request is not valid JSON.");
            }
            else if (ValidateRequest(request) is string validationError)
            {
                response = ActivationResponse.Rejected(
                    request.ActivationId,
                    validationError);
            }
            else
            {
                response = await DispatchAsync(
                    request,
                    connectionCancellationToken,
                    brokerCancellationToken).ConfigureAwait(false);
            }
        }

        await WriteFrameAsync(
            server,
            response,
            connectionCancellationToken).ConfigureAwait(false);
    }

    private async Task<ActivationResponse> DispatchAsync(
        ActivationRequest request,
        CancellationToken connectionCancellationToken,
        CancellationToken brokerCancellationToken)
    {
        var handler = RequestReceived;
        if (handler is null)
        {
            return ActivationResponse.Rejected(
                request.ActivationId,
                "No activation handler is registered.");
        }

        try
        {
            var dispatchTask = GetOrCreateDispatchTask(
                request,
                handler,
                brokerCancellationToken);
            return await dispatchTask.WaitAsync(
                connectionCancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (connectionCancellationToken.IsCancellationRequested
                || brokerCancellationToken.IsCancellationRequested)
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

    private Task<ActivationResponse> GetOrCreateDispatchTask(
        ActivationRequest request,
        Func<
            ActivationRequest,
            CancellationToken,
            Task<ActivationResponse>> handler,
        CancellationToken brokerCancellationToken)
    {
        Task<ActivationResponse>? overflowResponse = null;
        DispatchEntry? entry = null;
        lock (_dispatchGate)
        {
            PruneExpiredDispatchesUnsafe(DateTimeOffset.UtcNow);
            if (_dispatches.TryGetValue(request.ActivationId, out var existing))
            {
                entry = existing;
            }
            else
            {
                PruneCompletedDispatchesUnsafe();
                if (_dispatches.Count >= MaxRetainedDispatches)
                {
                    overflowResponse = Task.FromResult(
                        ActivationResponse.Rejected(
                            request.ActivationId,
                            "The activation broker is busy."));
                }
                else
                {
                    entry = new DispatchEntry(
                        dispatch =>
                            CompleteDispatchAsync(
                                dispatch,
                                handler,
                                request,
                                brokerCancellationToken));
                    _dispatches.Add(request.ActivationId, entry);
                }
            }
        }

        return overflowResponse
            ?? entry!.Response.Value;
    }

    private async Task<ActivationResponse> CompleteDispatchAsync(
        DispatchEntry entry,
        Func<
            ActivationRequest,
            CancellationToken,
            Task<ActivationResponse>> handler,
        ActivationRequest request,
        CancellationToken brokerCancellationToken)
    {
        try
        {
            var response = await handler(
                request,
                brokerCancellationToken).ConfigureAwait(false);
            if (response is null
                || response.ActivationId != request.ActivationId)
            {
                return ActivationResponse.Rejected(
                    request.ActivationId,
                    "The activation handler returned an invalid response.");
            }

            return !Enum.IsDefined(response.Kind)
                ? ActivationResponse.Rejected(
                    request.ActivationId,
                    "The activation handler returned an invalid response kind.")
                : response;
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
        finally
        {
            lock (_dispatchGate)
            {
                entry.CompletedAtUtc = DateTimeOffset.UtcNow;
            }
        }
    }

    private void PruneExpiredDispatchesUnsafe(DateTimeOffset utcNow)
    {
        var expirationThreshold = utcNow - CompletedDispatchRetention;
        foreach (var (activationId, entry) in _dispatches
            .Where(item => item.Value.CompletedAtUtc <= expirationThreshold)
            .ToArray())
        {
            _dispatches.Remove(activationId);
        }
    }

    private void PruneCompletedDispatchesUnsafe()
    {
        while (_dispatches.Count >= MaxRetainedDispatches)
        {
            var oldest = _dispatches
                .Where(item => item.Value.CompletedAtUtc is not null)
                .OrderBy(item => item.Value.CompletedAtUtc)
                .FirstOrDefault();
            if (oldest.Key == Guid.Empty)
            {
                break;
            }

            _dispatches.Remove(oldest.Key);
        }
    }

    private string? ValidateRequest(ActivationRequest request)
    {
        if (request.ProtocolVersion != BrokerProtocol.CurrentVersion)
        {
            return "The activation protocol version is not supported.";
        }

        if (request.ActivationId == Guid.Empty)
        {
            return "The activation ID is required.";
        }

        if (request.GroupId != _groupId)
        {
            return "The activation group does not match the broker.";
        }

        if (!Enum.IsDefined(request.Command))
        {
            return "The activation command is invalid.";
        }

        if (!Enum.IsDefined(request.Source))
        {
            return "The activation source is invalid.";
        }

        if (request.SentAtUtc == default
            || request.SentAtUtc.Offset != TimeSpan.Zero
            || request.SentAtUtc > DateTimeOffset.UtcNow + MaximumFutureSkew)
        {
            return "The activation timestamp is invalid.";
        }

        return null;
    }

    private NamedPipeServerStream CreateServer()
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(_sid),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: MaxFramePayloadBytes + 1,
            outBufferSize: MaxFramePayloadBytes + 1,
            security,
            HandleInheritability.None,
            additionalAccessRights: PipeAccessRights.ReadWrite);
    }

    private Task StopAsyncUnsafe()
    {
        if (_stopTask is not null)
        {
            return _stopTask;
        }

        if (!_started || _serverLoop is null)
        {
            return Task.CompletedTask;
        }

        _lifetimeCancellation?.Cancel();
        _stopTask = StopCoreAsync(
            _serverLoop,
            _lifetimeCancellation);
        return _stopTask;
    }

    private static async Task StopCoreAsync(
        Task serverLoop,
        CancellationTokenSource? cancellationSource)
    {
        try
        {
            await serverLoop.ConfigureAwait(false);
        }
        finally
        {
            cancellationSource?.Dispose();
        }
    }

    private static async Task<ActivationResponse> SendAttemptAsync(
        string pipeName,
        Guid activationId,
        byte[] requestFrame,
        CancellationToken cancellationToken)
    {
        await using var client = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        await client.ConnectAsync(
            cancellationToken).ConfigureAwait(false);
        await client.WriteAsync(
            requestFrame,
            cancellationToken).ConfigureAwait(false);
        await client.FlushAsync(cancellationToken).ConfigureAwait(false);

        var frame = await ReadFrameAsync(
            client,
            cancellationToken).ConfigureAwait(false);
        if (frame.Error is not null || frame.Payload.Length == 0)
        {
            throw new InvalidDataException(frame.Error);
        }

        var response = JsonSerializer.Deserialize(
            frame.Payload,
            ActivationMessageJsonContext.Default.ActivationResponse)
            ?? throw new InvalidDataException(
                "The activation broker returned an empty response.");
        if (!Enum.IsDefined(response.Kind)
            || response.ActivationId != activationId)
        {
            throw new InvalidDataException(
                "The activation broker returned an invalid response.");
        }

        return response;
    }

    private static async Task<FrameReadResult> ReadFrameAsync(
        PipeStream stream,
        CancellationToken cancellationToken)
    {
        var payload = new byte[MaxFramePayloadBytes];
        var buffer = new byte[4096];
        var payloadLength = 0;

        while (true)
        {
            var read = await stream.ReadAsync(
                buffer.AsMemory(),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return new FrameReadResult(
                    [],
                    "The activation frame ended before its newline.");
            }

            for (var index = 0; index < read; index++)
            {
                var value = buffer[index];
                if (value == (byte)'\n')
                {
                    if (index != read - 1)
                    {
                        return new FrameReadResult(
                            [],
                            "The activation frame contains data after its newline.");
                    }

                    return await CompleteFrameAsync(
                        stream,
                        payload.AsSpan(0, payloadLength).ToArray(),
                        cancellationToken).ConfigureAwait(false);
                }

                if (payloadLength == payload.Length)
                {
                    return new FrameReadResult(
                        [],
                        "The activation frame exceeds the 32 KiB limit.");
                }

                payload[payloadLength++] = value;
            }
        }
    }

    private static async Task<FrameReadResult> CompleteFrameAsync(
        PipeStream stream,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        using var probeCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        probeCancellation.CancelAfter(TrailingDataProbeTimeout);

        try
        {
            var extra = new byte[1];
            var read = await stream.ReadAsync(
                extra.AsMemory(),
                probeCancellation.Token).ConfigureAwait(false);
            return read == 0
                ? new FrameReadResult(payload, null)
                : new FrameReadResult(
                    [],
                    "The activation frame contains data after its newline.");
        }
        catch (OperationCanceledException)
            when (!cancellationToken.IsCancellationRequested)
        {
            return new FrameReadResult(payload, null);
        }
    }

    private static async Task WriteFrameAsync(
        NamedPipeServerStream server,
        ActivationResponse response,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            response,
            ActivationMessageJsonContext.Default.ActivationResponse);
        if (payload.Length > MaxFramePayloadBytes)
        {
            payload = JsonSerializer.SerializeToUtf8Bytes(
                ActivationResponse.Rejected(
                    response.ActivationId,
                    "The activation response exceeds the frame limit."),
                ActivationMessageJsonContext.Default.ActivationResponse);
        }

        await server.WriteAsync(
            WithNewline(payload),
            cancellationToken).ConfigureAwait(false);
        await server.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static byte[] WithNewline(ReadOnlySpan<byte> payload)
    {
        var frame = new byte[payload.Length + 1];
        payload.CopyTo(frame);
        frame[^1] = (byte)'\n';
        return frame;
    }

    private readonly record struct FrameReadResult(
        byte[] Payload,
        string? Error);

    private sealed class DispatchEntry
    {
        public DispatchEntry(
            Func<DispatchEntry, Task<ActivationResponse>> responseFactory)
        {
            Response = new Lazy<Task<ActivationResponse>>(
                () => responseFactory(this),
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        public Lazy<Task<ActivationResponse>> Response { get; }
        public DateTimeOffset? CompletedAtUtc { get; set; }
    }
}
