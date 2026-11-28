using System.Collections.Concurrent;

namespace GroupsOnTaskbar.App.Services;

internal static class StaTask
{
    internal const int BoundedCapacity = 64;
    internal const int WorkerCount = 1;
    internal const string WorkerThreadName =
        "GroupsOnTaskbar STA image worker";

    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    internal static bool IsWindows => OperatingSystem.IsWindows();

    public static async Task<T> RunAsync<T>(
        Func<T> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsWindows)
        {
            return await Task.Run(
                action,
                cancellationToken).ConfigureAwait(false);
        }

        return await WindowsStaWorker.Instance.RunAsync(
            action,
            cancellationToken).ConfigureAwait(false);
    }

    private interface IStaWorkItem
    {
        void Execute();
    }

    private sealed class StaWorkItem<T> : IStaWorkItem
    {
        private readonly Func<T> _action;
        private readonly CancellationToken _cancellationToken;
        private readonly SemaphoreSlim _capacity;
        private readonly TaskCompletionSource<T> _completion;
        private readonly CancellationTokenRegistration _registration;

        public StaWorkItem(
            Func<T> action,
            CancellationToken cancellationToken,
            SemaphoreSlim capacity)
        {
            _action = action;
            _cancellationToken = cancellationToken;
            _capacity = capacity;
            _completion = new TaskCompletionSource<T>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _registration = cancellationToken.Register(
                static state =>
                {
                    var workItem = (StaWorkItem<T>)state!;
                    workItem._completion.TrySetCanceled(
                        workItem._cancellationToken);
                },
                this);
        }

        public Task<T> Task => _completion.Task;

        public void Execute()
        {
            try
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var result = _action();
                _cancellationToken.ThrowIfCancellationRequested();
                _completion.TrySetResult(result);
            }
            catch (OperationCanceledException)
                when (_cancellationToken.IsCancellationRequested)
            {
                _completion.TrySetCanceled(_cancellationToken);
            }
            catch (Exception exception)
            {
                _completion.TrySetException(exception);
            }
            finally
            {
                try
                {
                    DisposeRegistration();
                }
                finally
                {
                    _capacity.Release();
                }
            }
        }

        public void FailBeforeEnqueue(Exception exception)
        {
            try
            {
                _completion.TrySetException(exception);
                DisposeRegistration();
            }
            finally
            {
                _capacity.Release();
            }
        }

        private void DisposeRegistration() => _registration.Dispose();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static class WindowsStaWorker
    {
        private static readonly Lazy<StaWorker> _instance = new(
            static () => new StaWorker(),
            LazyThreadSafetyMode.ExecutionAndPublication);

        public static StaWorker Instance => _instance.Value;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private sealed class StaWorker
    {
        private readonly BlockingCollection<IStaWorkItem> _queue =
            new BlockingCollection<IStaWorkItem>(
                new ConcurrentQueue<IStaWorkItem>(),
                BoundedCapacity);
        private readonly SemaphoreSlim _capacity = new(
            BoundedCapacity,
            BoundedCapacity);
        private readonly Thread _thread;

        public StaWorker()
        {
            _thread = new Thread(ProcessQueue)
            {
                IsBackground = true,
                Name = WorkerThreadName
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        public async Task<T> RunAsync<T>(
            Func<T> action,
            CancellationToken cancellationToken)
        {
            await _capacity.WaitAsync(cancellationToken).ConfigureAwait(false);
            StaWorkItem<T>? workItem = null;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                workItem = new StaWorkItem<T>(
                    action,
                    cancellationToken,
                    _capacity);
                _queue.Add(workItem);
            }
            catch (Exception exception)
            {
                if (workItem is null)
                {
                    _capacity.Release();
                    throw;
                }

                workItem.FailBeforeEnqueue(exception);
                return await workItem.Task.ConfigureAwait(false);
            }

            return await workItem.Task.ConfigureAwait(false);
        }

        private void ProcessQueue()
        {
            while (true)
            {
                try
                {
                    var workItem = _queue.Take();
                    // Synchronous STA work cannot be interrupted. Cancellation
                    // completes the caller's task, while capacity remains
                    // reserved until Execute releases it.
                    workItem.Execute();
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
