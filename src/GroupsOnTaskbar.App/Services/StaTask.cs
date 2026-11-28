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

    public static Task<T> RunAsync<T>(
        Func<T> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsWindows)
        {
            return Task.Run(action, cancellationToken);
        }

        return WindowsStaWorker.Instance.RunAsync(action, cancellationToken);
    }

    private interface IStaWorkItem
    {
        void Execute();
    }

    private sealed class StaWorkItem<T> : IStaWorkItem
    {
        private readonly Func<T> _action;
        private readonly CancellationToken _cancellationToken;
        private readonly TaskCompletionSource<T> _completion;
        private readonly CancellationTokenRegistration _registration;

        public StaWorkItem(
            Func<T> action,
            CancellationToken cancellationToken)
        {
            _action = action;
            _cancellationToken = cancellationToken;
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
                DisposeRegistration();
            }
        }

        public void DisposeRegistration() => _registration.Dispose();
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

        public Task<T> RunAsync<T>(
            Func<T> action,
            CancellationToken cancellationToken)
        {
            var workItem = new StaWorkItem<T>(action, cancellationToken);
            if (_queue.TryAdd(workItem, 0))
            {
                return workItem.Task;
            }

            workItem.DisposeRegistration();
            return Task.FromException<T>(
                new IOException(
                    "The Windows icon extraction queue is full."));
        }

        private void ProcessQueue()
        {
            while (true)
            {
                try
                {
                    var workItem = _queue.Take();
                    workItem.Execute();
                }
                catch (Exception)
                {
                }
            }
        }
    }
}
