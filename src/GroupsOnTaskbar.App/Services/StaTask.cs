namespace GroupsOnTaskbar.App.Services;

internal static class StaTask
{
    public static Task<T> RunAsync<T>(
        Func<T> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsWindows())
        {
            return Task.Run(action, cancellationToken);
        }

        var completion = new TaskCompletionSource<T>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;
        var thread = new Thread(
            () =>
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    completion.TrySetResult(action());
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    completion.TrySetCanceled(cancellationToken);
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
                finally
                {
                    registration.Dispose();
                }
            })
        {
            IsBackground = true,
            Name = "GroupsOnTaskbar STA image worker"
        };
        thread.SetApartmentState(ApartmentState.STA);
        registration = cancellationToken.Register(
            () => completion.TrySetCanceled(cancellationToken));
        try
        {
            thread.Start();
        }
        catch
        {
            registration.Dispose();
            throw;
        }

        return completion.Task;
    }
}
