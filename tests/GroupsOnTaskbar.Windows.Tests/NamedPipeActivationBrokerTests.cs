using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using GroupsOnTaskbar.App.Activation;
using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.Windows.Tests;

public sealed class NamedPipeActivationBrokerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Same_user_request_is_acknowledged_and_claim_remains_single_owner()
    {
        await using var owner = await SingleInstanceClaim.TryAcquireAsync(
            BrokerIdentity.GroupMutexName(
                WindowsTestFixtures.Sid,
                WindowsTestFixtures.GroupId));
        Assert.NotNull(owner);

        var received = new TaskCompletionSource<ActivationRequest>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            received.TrySetResult(request);
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var request = CreateRequest(WindowsTestFixtures.GroupId);
        var response = await NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);

        Assert.Equal(ActivationResponseKind.Acknowledged, response.Kind);
        Assert.Equal(request.ActivationId, response.ActivationId);
        Assert.Equal(
            request.GroupId,
            (await received.Task.WaitAsync(TimeSpan.FromSeconds(2))).GroupId);
        await using var second = await SingleInstanceClaim.TryAcquireAsync(
            BrokerIdentity.GroupMutexName(
                WindowsTestFixtures.Sid,
                WindowsTestFixtures.GroupId));
        Assert.Null(second);
    }

    [Fact]
    public async Task Completed_duplicate_activation_is_dispatched_once()
    {
        var dispatchCount = 0;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            Interlocked.Increment(ref dispatchCount);
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var request = CreateRequest(WindowsTestFixtures.GroupId);
        var first = await NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        var second = await NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);

        Assert.Equal(first, second);
        Assert.Equal(1, dispatchCount);
    }

    [Fact]
    public async Task Connection_retry_joins_pending_dispatch_without_canceling_it()
    {
        var dispatchCount = 0;
        var handlerStarted = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHandler = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += async (request, cancellationToken) =>
        {
            Interlocked.Increment(ref dispatchCount);
            handlerStarted.TrySetResult(cancellationToken);
            await releaseHandler.Task.WaitAsync(cancellationToken);
            return ActivationResponse.Acknowledged(request.ActivationId);
        };
        await server.StartAsync(CancellationToken.None);

        var request = CreateRequest(WindowsTestFixtures.GroupId);
        var stopwatch = Stopwatch.StartNew();
        var sendTask = NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        var handlerCancellationToken = await handlerStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(1));
        await Task.Delay(TimeSpan.FromMilliseconds(700));
        var handlerWasCanceled = handlerCancellationToken.IsCancellationRequested;
        releaseHandler.TrySetResult();

        var response = await sendTask;
        stopwatch.Stop();

        Assert.Equal(ActivationResponseKind.Acknowledged, response.Kind);
        Assert.Equal(request.ActivationId, response.ActivationId);
        Assert.False(handlerWasCanceled);
        Assert.Equal(1, dispatchCount);
        Assert.True(
            stopwatch.Elapsed <= TimeSpan.FromMilliseconds(1200),
            $"The send took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task Request_for_another_group_is_rejected_without_dispatch()
    {
        var dispatched = false;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            dispatched = true;
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var request = CreateRequest(Guid.NewGuid());
        var response = await SendRawAsync(
            JsonSerializer.Serialize(request) + '\n');

        Assert.Equal(ActivationResponseKind.Rejected, response.Kind);
        Assert.Equal(request.ActivationId, response.ActivationId);
        Assert.False(dispatched);
    }

    [Fact]
    public async Task Invalid_protocol_request_is_rejected_without_dispatch()
    {
        var dispatched = false;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            dispatched = true;
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var request = CreateRequest(WindowsTestFixtures.GroupId) with
        {
            ProtocolVersion = 0
        };
        var response = await SendRawAsync(
            JsonSerializer.Serialize(request) + '\n');

        Assert.Equal(ActivationResponseKind.Rejected, response.Kind);
        Assert.Equal(request.ActivationId, response.ActivationId);
        Assert.False(dispatched);
    }

    [Fact]
    public async Task Malformed_and_oversized_frames_are_rejected()
    {
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
            Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        await server.StartAsync(CancellationToken.None);

        var malformed = await SendRawAsync("{not-json}\n");
        var oversized = await SendRawAsync(
            new string('x', NamedPipeActivationBroker.MaxFramePayloadBytes + 1)
            + '\n');

        Assert.Equal(ActivationResponseKind.Rejected, malformed.Kind);
        Assert.Equal(ActivationResponseKind.Rejected, oversized.Kind);
    }

    [Fact]
    public async Task Request_with_more_than_one_newline_is_rejected()
    {
        var dispatched = false;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            dispatched = true;
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var frame = JsonSerializer.Serialize(CreateRequest(WindowsTestFixtures.GroupId));
        var response = await SendRawAsync(frame + "\n\n");

        Assert.Equal(ActivationResponseKind.Rejected, response.Kind);
        Assert.False(dispatched);
    }

    [Fact]
    public async Task Trailing_data_written_in_a_later_chunk_is_rejected()
    {
        var dispatched = false;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            dispatched = true;
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var pipeName = BrokerIdentity.GroupPipeName(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        await using var client = CreateRawClient(pipeName);
        await client.ConnectAsync(
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        var frame = JsonSerializer.Serialize(
            CreateRequest(WindowsTestFixtures.GroupId));
        await client.WriteAsync(Encoding.UTF8.GetBytes(frame + '\n'));
        await client.FlushAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(2));
        await client.WriteAsync(Encoding.UTF8.GetBytes("\n"));
        await client.FlushAsync();

        var response = await ReadResponseAsync(client);

        Assert.Equal(ActivationResponseKind.Rejected, response.Kind);
        Assert.False(dispatched);
    }

    [Fact]
    public async Task Send_retries_after_an_unresponsive_connection()
    {
        var groupId = Guid.NewGuid();
        var pipeName = BrokerIdentity.GroupPipeName(
            WindowsTestFixtures.Sid,
            groupId);
        var acceptedConnections = 0;
        var firstAccepted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var stalledConnectionCancellation =
            new CancellationTokenSource();

        await using var firstServer = CreateRawServer(pipeName);
        var stalledTask = StallConnectionAsync(
            firstServer,
            firstAccepted,
            () => Interlocked.Increment(ref acceptedConnections),
            stalledConnectionCancellation.Token);
        var request = CreateRequest(groupId);
        var stopwatch = Stopwatch.StartNew();
        var sendTask = NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);

        try
        {
            await firstAccepted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            await using var secondServer = CreateRawServer(pipeName);
            var acknowledgedTask = AcknowledgeConnectionAsync(
                secondServer,
                () => Interlocked.Increment(ref acceptedConnections),
                CancellationToken.None);

            var response = await sendTask;
            stopwatch.Stop();
            await acknowledgedTask;

            Assert.Equal(
                ActivationResponseKind.Acknowledged,
                response.Kind);
            Assert.Equal(request.ActivationId, response.ActivationId);
            Assert.Equal(2, acceptedConnections);
            Assert.True(
                stopwatch.Elapsed <= TimeSpan.FromMilliseconds(1200),
                $"The send took {stopwatch.Elapsed}.");
        }
        finally
        {
            stalledConnectionCancellation.Cancel();
            try
            {
                await stalledTask;
            }
            catch (OperationCanceledException)
                when (stalledConnectionCancellation.IsCancellationRequested)
            {
            }
        }
    }

    [Fact]
    public async Task Stalled_connection_does_not_block_the_next_activation()
    {
        var dispatchCount = 0;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += (request, _) =>
        {
            Interlocked.Increment(ref dispatchCount);
            return Task.FromResult(
                ActivationResponse.Acknowledged(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var pipeName = BrokerIdentity.GroupPipeName(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        await using var stalledClient = CreateRawClient(pipeName);
        await stalledClient.ConnectAsync(
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        var stalledRequest = JsonSerializer.Serialize(
            CreateRequest(WindowsTestFixtures.GroupId));
        await stalledClient.WriteAsync(Encoding.UTF8.GetBytes(stalledRequest));
        await stalledClient.FlushAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        var request = CreateRequest(WindowsTestFixtures.GroupId);
        var stopwatch = Stopwatch.StartNew();
        var response = await NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);
        stopwatch.Stop();

        Assert.Equal(ActivationResponseKind.Acknowledged, response.Kind);
        Assert.Equal(request.ActivationId, response.ActivationId);
        Assert.Equal(1, dispatchCount);
        Assert.True(
            stopwatch.Elapsed <= TimeSpan.FromMilliseconds(1200),
            $"The send took {stopwatch.Elapsed}.");
    }

    [Fact]
    public void Broker_constructor_rejects_a_malformed_SID()
    {
        Assert.Throws<ArgumentException>(
            () => new NamedPipeActivationBroker(
                "not-a-sid",
                WindowsTestFixtures.GroupId));
    }

    [Fact]
    public async Task Missing_broker_returns_rejection_within_total_timeout()
    {
        var request = CreateRequest(Guid.NewGuid());
        var stopwatch = Stopwatch.StartNew();

        var response = await NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);

        stopwatch.Stop();
        Assert.Equal(ActivationResponseKind.Rejected, response.Kind);
        Assert.Equal(request.ActivationId, response.ActivationId);
        Assert.True(
            stopwatch.Elapsed <= TimeSpan.FromMilliseconds(1200),
            $"The send took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task Released_claim_allows_the_next_owner()
    {
        var mutexName = BrokerIdentity.GroupMutexName(
            WindowsTestFixtures.Sid,
            Guid.NewGuid());
        var owner = await SingleInstanceClaim.TryAcquireAsync(mutexName);
        Assert.NotNull(owner);
        await owner.DisposeAsync();

        await using var successor =
            await SingleInstanceClaim.TryAcquireAsync(mutexName);
        Assert.NotNull(successor);
    }

    [Fact]
    public void Abandoned_mutex_is_not_claimed_as_a_new_fan()
    {
        var mutexName = BrokerIdentity.GroupMutexName(
            WindowsTestFixtures.Sid,
            Guid.NewGuid());
        using var ownerAcquired = new ManualResetEventSlim();
        var ownerThread = new Thread(() =>
        {
            var mutex = new Mutex(initiallyOwned: false, mutexName);
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
            {
                return;
            }

            ownerAcquired.Set();
        })
        {
            IsBackground = false
        };

        ownerThread.Start();
        Assert.True(
            ownerAcquired.Wait(TimeSpan.FromSeconds(2)),
            "The mutex-owning thread did not acquire the mutex.");
        ownerThread.Join(TimeSpan.FromSeconds(5));
        Assert.False(ownerThread.IsAlive);

        Assert.Null(SingleInstanceClaim.TryAcquire(mutexName));
    }

    private static ActivationRequest CreateRequest(Guid? groupId)
        => new(
            BrokerProtocol.CurrentVersion,
            Guid.NewGuid(),
            groupId,
            ActivationCommand.Toggle,
            ActivationSource.NewProcess,
            CursorX: 1200,
            CursorY: 1380,
            TargetDisplayId: "DISPLAY-TEST",
            SentAtUtc: DateTimeOffset.UtcNow);

    private static async Task<ActivationResponse> SendRawAsync(string frame)
    {
        var pipeName = BrokerIdentity.GroupPipeName(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        await using var client = CreateRawClient(pipeName);
        await client.ConnectAsync(TimeSpan.FromSeconds(1), CancellationToken.None);
        await client.WriteAsync(Encoding.UTF8.GetBytes(frame));
        await client.FlushAsync();

        return await ReadResponseAsync(client);
    }

    private static NamedPipeClientStream CreateRawClient(string pipeName)
        => new(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

    private static NamedPipeServerStream CreateRawServer(string pipeName)
        => new(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 2,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

    private static async Task<ActivationResponse> ReadResponseAsync(
        NamedPipeClientStream client)
    {
        var responseLine = await ReadLineAsync(client);
        return JsonSerializer.Deserialize<ActivationResponse>(
            responseLine,
            JsonOptions)
            ?? throw new InvalidOperationException(
                "The broker returned an empty response.");
    }

    private static async Task<string> ReadLineAsync(PipeStream stream)
    {
        using var reader = new StreamReader(
            stream,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            leaveOpen: true);
        return await reader.ReadLineAsync()
            .WaitAsync(TimeSpan.FromSeconds(2))
            ?? throw new InvalidOperationException("The broker returned no frame.");
    }

    private static async Task StallConnectionAsync(
        NamedPipeServerStream server,
        TaskCompletionSource firstAccepted,
        Action accepted,
        CancellationToken cancellationToken)
    {
        await server.WaitForConnectionAsync(cancellationToken);
        accepted();
        firstAccepted.TrySetResult();
        await ReadLineAsync(server);
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    }

    private static async Task AcknowledgeConnectionAsync(
        NamedPipeServerStream server,
        Action accepted,
        CancellationToken cancellationToken)
    {
        await server.WaitForConnectionAsync(cancellationToken);
        accepted();
        var requestLine = await ReadLineAsync(server);
        var request = JsonSerializer.Deserialize<ActivationRequest>(
            requestLine,
            JsonOptions)
            ?? throw new InvalidOperationException(
                "The client sent an empty request.");
        var response = ActivationResponse.Acknowledged(request.ActivationId);
        await server.WriteAsync(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response) + '\n'),
            cancellationToken);
        await server.FlushAsync(cancellationToken);
    }
}
