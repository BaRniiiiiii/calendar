using System.Text.RegularExpressions;

namespace DailyPlanner;

public sealed class DayPlan
{
    public string Start { get; set; } = "09:00";
    public string End { get; set; } = "18:00";
    public int BreakMinutes { get; set; } = 0;
    public List<WorkItem> Items { get; set; } = new();
}

public sealed class WorkItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = "";
    public int Duration { get; set; } = 20;
    public string Priority { get; set; } = "Середній";
    public bool Meeting { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public int? Pinned { get; set; }
    public bool Done { get; set; }
    public int Actual { get; set; }
}

public sealed record TimeBlock(WorkItem Item, int Start, int End);
public sealed record Schedule(List<TimeBlock> Blocks, List<WorkItem> Unplaced, List<string> Problems);

public static class PlannerEngine
{
    public static int? Minutes(string text) => TimeOnly.TryParseExact(text.Trim(), "HH:mm", out var t) ? t.Hour * 60 + t.Minute : null;
    public static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    public static int Estimate(string title) => Regex.IsMatch(title.ToLowerInvariant(), "картин|ікон|зображ") ? 8 : Regex.IsMatch(title.ToLowerInvariant(), "лист|пошта|напис|люд") ? 20 : Regex.IsMatch(title.ToLowerInvariant(), "звіт|презентац|аналіз") ? 40 : 20;
    public static string Priority(string title) => Regex.IsMatch(title.ToLowerInvariant(), "термін|дедлайн|сьогодні до|важлив|критич") ? "Високий" : Regex.IsMatch(title.ToLowerInvariant(), "рутин|пошта|лист|коли буде час") ? "Низький" : "Середній";

    public static Schedule Build(DayPlan plan, DateTime day, DateTime now)
    {
        if (plan.Items.Any(x => string.IsNullOrWhiteSpace(x.Title)))
            return Build(new DayPlan { Start = plan.Start, End = plan.End, BreakMinutes = plan.BreakMinutes, Items = plan.Items.Where(x => !string.IsNullOrWhiteSpace(x.Title)).ToList() }, day, now);
        var blocks = new List<TimeBlock>();
        var unplaced = new List<WorkItem>();
        var problems = new List<string>();
        int start = Minutes(plan.Start) ?? 540, end = Minutes(plan.End) ?? 1080;
        if (end <= start) return new(blocks, plan.Items.Where(x => !x.Done).ToList(), new() { "Кінець робочого дня має бути після початку." });
        int floor = day.Date == now.Date ? Math.Max(start, now.Hour * 60 + now.Minute) : start;
        // Meetings stay visible at their real time, even when part of the day has passed.
        foreach (var item in plan.Items.Where(x => !x.Done && x.Meeting))
        {
            int? a = Minutes(item.From), b = Minutes(item.To);
            if (a is null || b is null || b <= a) { problems.Add($"Нарада «{item.Title}»: перевір час."); unplaced.Add(item); continue; }
            blocks.Add(new(item, a.Value, b.Value));
        }
        bool Free(int a, int b) => a >= floor && b <= end && !blocks.Any(x => a < x.End && b > x.Start);
        foreach (var item in plan.Items.Where(x => !x.Done && !x.Meeting && (x.From.Length > 0 || x.To.Length > 0)))
        {
            int? a = Minutes(item.From), b = Minutes(item.To);
            if (a is null || b is null || b <= a) { problems.Add($"«{item.Title}»: вкажи початок і завершення."); unplaced.Add(item); continue; }
            item.Duration = b.Value - a.Value;
            // Expired fixed tasks become flexible for today instead of staying in the past.
            if (day.Date == now.Date && b <= floor) { item.From = ""; item.To = ""; item.Pinned = null; continue; }
            int actualStart = day.Date == now.Date ? Math.Max(a.Value, floor) : a.Value;
            int actualEnd = actualStart + item.Duration;
            if (!Free(actualStart, actualEnd)) { problems.Add($"«{item.Title}»: заданий час перетинається з іншою справою або виходить за робочий день."); unplaced.Add(item); }
            else blocks.Add(new(item, actualStart, actualEnd));
        }
        var flexible = plan.Items.Where(x => !x.Done && !x.Meeting && x.From.Length == 0 && x.To.Length == 0).ToList();
        foreach (var item in flexible.Where(x => x.Pinned.HasValue))
        {
            int a = item.Pinned!.Value;
            if (Free(a, a + item.Duration)) blocks.Add(new(item, a, a + item.Duration));
            else item.Pinned = null;
        }
        foreach (var item in flexible.Where(x => !blocks.Any(b => b.Item.Id == x.Id)).OrderBy(x => x.Priority == "Високий" ? 0 : x.Priority == "Низький" ? 2 : 1).ThenBy(x => plan.Items.IndexOf(x)))
        {
            int cursor = floor;
            foreach (var busy in blocks.OrderBy(x => x.Start))
            {
                if (busy.End <= cursor) continue;
                if (cursor + item.Duration <= busy.Start) break;
                cursor = Math.Max(cursor, busy.End);
            }
            if (cursor + item.Duration > end) { unplaced.Add(item); continue; }
            blocks.Add(new(item, cursor, cursor + Math.Max(1, item.Duration)));
            // Optional breaks never cause a task that fits without them to be rejected.
            if (plan.BreakMinutes > 0 && item.Duration >= 40 && cursor + item.Duration + plan.BreakMinutes <= end)
            {
                int e = cursor + item.Duration;
                if (!blocks.Any(x => x.Start < e + plan.BreakMinutes && x.End > e))
                    blocks.Add(new(new WorkItem { Id = "pause-" + item.Id, Title = "Коротка пауза", Meeting = true }, e, e + plan.BreakMinutes));
            }
        }
        if (unplaced.Count > 0 && plan.BreakMinutes > 0)
        {
            var reduced = new DayPlan { Start = plan.Start, End = plan.End, Items = plan.Items, BreakMinutes = 0 };
            var withoutPauses = Build(reduced, day, now);
            if (withoutPauses.Unplaced.Count < unplaced.Count) return withoutPauses;
        }
        return new(blocks.OrderBy(x => x.Start).ToList(), unplaced.DistinctBy(x => x.Id).ToList(), problems);
    }
}
