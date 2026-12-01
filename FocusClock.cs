using System.Diagnostics;

namespace DailyPlanner;

public sealed class FocusClock
{
    readonly Func<TimeSpan> monotonic;
    TimeSpan started;
    public string? ItemId { get; private set; }
    public TimeSpan Elapsed => ItemId == null ? TimeSpan.Zero : monotonic() - started;

    public FocusClock(Func<TimeSpan>? monotonic = null)
    {
        var watch = Stopwatch.StartNew();
        this.monotonic = monotonic ?? (() => watch.Elapsed);
    }
    public void Start(string itemId)
    {
        if (ItemId != null) throw new InvalidOperationException("Спочатку зупиніть поточний таймер.");
        ItemId = itemId; started = monotonic();
    }
    public TimeSpan Checkpoint()
    {
        var elapsed = Elapsed; started = monotonic(); return elapsed;
    }
    public TimeSpan Stop()
    {
        var elapsed = Elapsed; ItemId = null; return elapsed;
    }
}
