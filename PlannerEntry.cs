namespace DailyPlanner;

public sealed class PlannerEntry
{
    public long Id { get; init; }
    public string Title { get; init; } = "";
    public string Start { get; init; } = "";
    public string End { get; init; } = "";
    public string Priority { get; init; } = "Середній";
    public bool IsCompleted { get; init; }

    public string Interval => $"{Start} — {End}";
    public string Status => IsCompleted ? "Виконано" : "Заплановано";
}
