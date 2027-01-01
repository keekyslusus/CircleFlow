namespace CircleToSearch.Tests;

internal sealed class TestOverlayWarmup : IDisposable
{
    private int _disposeCalls;

    public int DisposeCalls => Volatile.Read(ref _disposeCalls);

    public void Dispose() => Interlocked.Increment(ref _disposeCalls);
}
