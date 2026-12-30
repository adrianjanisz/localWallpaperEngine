namespace LocalWallpaper;

/// <summary>Calls back on the main thread at a steady rate, and sleeps completely while paused.</summary>
internal sealed class FramePacer : IDisposable
{
    private readonly SynchronizationContext main;
    private readonly Action frame;
    private long interval; // in 100 ns units
    private readonly ManualResetEvent running = new(false);
    private volatile bool stopping;
    private int waiting;

    public FramePacer(int fps, Action frame)
    {
        main = SynchronizationContext.Current ?? throw new InvalidOperationException("Needs the main thread");
        this.frame = frame;
        Fps = fps;
        new Thread(Loop) { IsBackground = true, Name = "Frame pacer" }.Start();
    }

    public int Fps { set => Volatile.Write(ref interval, 10_000_000 / value); }
    public bool Running { set { if (value) running.Set(); else running.Reset(); } }

    private void Loop()
    {
        // A precise timer for this app only, instead of speeding up the clock for the whole system.
        nint timer = Native.CreateWaitableTimerEx(0, null, 0x2 /* high resolution */, 0x1F0003);
        if (timer == 0) timer = Native.CreateWaitableTimerEx(0, null, 0, 0x1F0003);
        long next = DateTime.UtcNow.Ticks;
        while (!stopping)
        {
            running.WaitOne();
            long now = DateTime.UtcNow.Ticks, interval = Volatile.Read(ref this.interval);
            next = Math.Max(next + interval, now);
            long due = -Math.Max(1, Math.Min(next - now, interval));
            Native.SetWaitableTimer(timer, ref due, 0, 0, 0, false);
            Native.WaitForSingleObject(timer, 1000);
            // If the main thread is behind, drop frames rather than queueing them up.
            if (Interlocked.Exchange(ref waiting, 1) == 0)
                main.Post(_ => { Volatile.Write(ref waiting, 0); if (!stopping) frame(); }, null);
        }
    }

    public void Dispose() { stopping = true; running.Set(); }
}
