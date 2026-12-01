using BlueBetter.Core;
using Xunit;

namespace BlueBetter.Core.Tests;

public sealed class TolerantTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(50);
    private readonly List<Exception> _reported = [];

    private Task<string> ReadAsync(Func<Task<string>> read, CancellationToken ct = default) =>
        Tolerant.ReadAsync(read, () => "basic", Timeout, TimeProvider.System, _reported.Add, ct);

    [Fact]
    public async Task KeepsAReadingThatWorks()
    {
        Assert.Equal("full", await ReadAsync(() => Task.FromResult("full")));
        Assert.Empty(_reported);
    }

    [Fact]
    public async Task ReplacesAReadingThatFailsAndReportsIt()
    {
        Assert.Equal("basic", await ReadAsync(() => Task.FromException<string>(new InvalidOperationException())));
        Assert.IsType<InvalidOperationException>(Assert.Single(_reported));
    }

    [Fact]
    public async Task ReplacesAReadingThatThrowsBeforeStarting()
    {
        Assert.Equal("basic", await ReadAsync(() => throw new InvalidOperationException()));
        Assert.Single(_reported);
    }

    [Fact]
    public async Task DoesNotWaitForeverForADeviceThatNeverAnswers()
    {
        var never = new TaskCompletionSource<string>();
        Assert.Equal("basic", await ReadAsync(() => never.Task).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsType<TimeoutException>(Assert.Single(_reported));
    }

    [Fact]
    public async Task ClosingTheAppIsNotAProblemToReport()
    {
        using var closing = new CancellationTokenSource();
        await closing.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ReadAsync(() => new TaskCompletionSource<string>().Task, closing.Token));
        Assert.Empty(_reported);
    }
}
