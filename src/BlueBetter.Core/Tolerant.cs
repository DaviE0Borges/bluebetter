namespace BlueBetter.Core;

/// <summary>One device that fails, or never answers, must not take the others down with it.</summary>
public static class Tolerant
{
    /// <summary>The fallback replaces a failed or late reading. The caller's own cancellation still propagates.</summary>
    public static async Task<T> ReadAsync<T>(
        Func<Task<T>> read, Func<T> fallback, TimeSpan timeout, TimeProvider clock, Action<Exception> report, CancellationToken ct)
    {
        try
        {
            return await read().WaitAsync(timeout, clock, ct);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            report(exception);
            return fallback();
        }
    }
}
