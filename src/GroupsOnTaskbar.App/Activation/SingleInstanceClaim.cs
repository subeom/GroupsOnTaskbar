namespace GroupsOnTaskbar.App.Activation;

public sealed class SingleInstanceClaim : IDisposable, IAsyncDisposable
{
    private Mutex? _mutex;

    private SingleInstanceClaim(Mutex mutex)
    {
        _mutex = mutex;
    }

    public static SingleInstanceClaim? TryAcquire(string mutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);

        var mutex = new Mutex(initiallyOwned: false, mutexName);
        try
        {
            if (!mutex.WaitOne(0))
            {
                mutex.Dispose();
                return null;
            }

            return new SingleInstanceClaim(mutex);
        }
        catch (AbandonedMutexException)
        {
            mutex.Dispose();
            return null;
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
    }

    public static Task<SingleInstanceClaim?> TryAcquireAsync(
        string mutexName,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(TryAcquire(mutexName));
    }

    public void Dispose()
    {
        var mutex = Interlocked.Exchange(ref _mutex, null);
        if (mutex is null)
        {
            return;
        }

        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }
        finally
        {
            mutex.Dispose();
        }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
