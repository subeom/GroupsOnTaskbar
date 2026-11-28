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
        server.RequestReceived += request =>
        {
            received.TrySetResult(request);
            return Task.FromResult(ActivationResponse.Ack(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var request = CreateRequest(WindowsTestFixtures.GroupId);
        var response = await NamedPipeActivationBroker.SendAsync(
            WindowsTestFixtures.Sid,
            request,
            TimeSpan.FromSeconds(1),
            CancellationToken.None);

        Assert.Equal(ActivationResponseKind.Ack, response.Kind);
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
    public async Task Request_for_another_group_is_rejected_without_dispatch()
    {
        var dispatched = false;
        await using var server = new NamedPipeActivationBroker(
            WindowsTestFixtures.Sid,
            WindowsTestFixtures.GroupId);
        server.RequestReceived += request =>
        {
            dispatched = true;
            return Task.FromResult(ActivationResponse.Ack(request.ActivationId));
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
        server.RequestReceived += request =>
        {
            dispatched = true;
            return Task.FromResult(ActivationResponse.Ack(request.ActivationId));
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
        server.RequestReceived += request =>
            Task.FromResult(ActivationResponse.Ack(request.ActivationId));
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
        server.RequestReceived += request =>
        {
            dispatched = true;
            return Task.FromResult(ActivationResponse.Ack(request.ActivationId));
        };
        await server.StartAsync(CancellationToken.None);

        var frame = JsonSerializer.Serialize(CreateRequest(WindowsTestFixtures.GroupId));
        var response = await SendRawAsync(frame + "\n\n");

        Assert.Equal(ActivationResponseKind.Rejected, response.Kind);
        Assert.False(dispatched);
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
        await using var client = new NamedPipeClientStream(
            ".",
            BrokerIdentity.GroupPipeName(
                WindowsTestFixtures.Sid,
                WindowsTestFixtures.GroupId),
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        await client.ConnectAsync(TimeSpan.FromSeconds(1), CancellationToken.None);
        await client.WriteAsync(Encoding.UTF8.GetBytes(frame));
        await client.FlushAsync();

        using var reader = new StreamReader(
            client,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            leaveOpen: true);
        var responseLine = await reader.ReadLineAsync()
            .WaitAsync(TimeSpan.FromSeconds(2))
            ?? throw new InvalidOperationException("The broker returned no frame.");
        return JsonSerializer.Deserialize<ActivationResponse>(responseLine, JsonOptions)
            ?? throw new InvalidOperationException("The broker returned an empty response.");
    }
}
