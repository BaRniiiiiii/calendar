using System.Text.RegularExpressions;

namespace DailyPlanner;

public sealed class DayPlan
{
    public string Start { get; set; } = "09:00";
    public string End { get; set; } = "18:00";
    public int BreakMinutes { get; set; } = 0;
    public List<WorkItem> Items { get; set; } = new();
    public List<TimeReservation> Reservations { get; set; } = new();
}

public sealed record TimeReservation(string ItemId, int Start, int End);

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
    public double TrackedSeconds { get; set; }
    public string Notes { get; set; } = "";
    public string Project { get; set; } = "";
    public List<ChecklistItem> Checklist { get; set; } = new();
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class ChecklistItem
{
    public string Title { get; set; } = "";
    public bool Done { get; set; }
}

public sealed record TimeBlock(WorkItem Item, int Start, int End);
public sealed record Schedule(List<TimeBlock> Blocks, List<WorkItem> Unplaced, List<string> Problems);
public sealed record TimeBudget(int FreeMinutes, int LongestGap, int TaskMinutes, int MeetingMinutes);

public static class PlannerEngine
{
    public static TimeBudget Budget(DayPlan plan, Schedule schedule, DateTime day, DateTime now)
    {
        int start = Minutes(plan.Start) ?? 540, end = Minutes(plan.End) ?? 1080;
        int floor = day.Date == now.Date ? Math.Max(start, now.Hour * 60 + now.Minute) : start;
        int cursor = floor, free = 0, longest = 0;
        foreach (var block in schedule.Blocks.OrderBy(x => x.Start))
        {
            if (block.End <= cursor || block.Start >= end) continue;
            int gap = Math.Max(0, block.Start - cursor); free += gap; longest = Math.Max(longest, gap);
            cursor = Math.Max(cursor, Math.Min(end, block.End));
        }
        int tail = Math.Max(0, end - cursor); free += tail; longest = Math.Max(longest, tail);
        return new(free, longest, schedule.Blocks.Where(x => !x.Item.Meeting).Sum(x => x.End - x.Start), schedule.Blocks.Where(x => x.Item.Meeting && !x.Item.Id.StartsWith("pause-")).Sum(x => x.End - x.Start));
    }
    public static int? Minutes(string? text) => TimeOnly.TryParseExact(text?.Trim(), new[] { "HH:mm", "H:mm" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t.Hour * 60 + t.Minute : null;
    public static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    public static int Estimate(string title) => Regex.IsMatch(title.ToLowerInvariant(), "картин|ікон|зображ") ? 8 : Regex.IsMatch(title.ToLowerInvariant(), "лист|пошта|напис|люд") ? 20 : Regex.IsMatch(title.ToLowerInvariant(), "звіт|презентац|аналіз") ? 40 : 20;
    public static string Priority(string title) => Regex.IsMatch(title.ToLowerInvariant(), "термін|дедлайн|сьогодні до|важлив|критич") ? "Високий" : Regex.IsMatch(title.ToLowerInvariant(), "рутин|пошта|лист|коли буде час") ? "Низький" : "Середній";

    public static Schedule Build(DayPlan plan, DateTime day, DateTime now, bool keepReservations = false)
    {
        if (plan.Items.Any(x => string.IsNullOrWhiteSpace(x.Title)))
            return Build(new DayPlan { Start = plan.Start, End = plan.End, BreakMinutes = plan.BreakMinutes, Reservations = plan.Reservations, Items = plan.Items.Where(x => !string.IsNullOrWhiteSpace(x.Title)).ToList() }, day, now, keepReservations);
        var blocks = new List<TimeBlock>();
        var unplaced = new List<WorkItem>();
        var problems = new List<string>();
        if (Minutes(plan.Start) is not int start || Minutes(plan.End) is not int end)
            return new(blocks, plan.Items.Where(x => !x.Done).ToList(), new() { "Вкажіть початок і завершення роботи у форматі 09:00." });
        if (end <= start) return new(blocks, plan.Items.Where(x => !x.Done).ToList(), new() { "Кінець робочого дня має бути після початку." });
        int floor = day.Date == now.Date ? Math.Max(start, now.Hour * 60 + now.Minute) : start;
        // Meetings stay visible at their real time, even when part of the day has passed.
        var items = plan.Items.Where(x => !x.Done).DistinctBy(x => x.Id).ToList();
        var invalid = items.Where(x => !x.Meeting && x.Duration <= 0).ToList();
        foreach (var item in invalid) { problems.Add($"«{item.Title}»: тривалість має бути більшою за нуль."); unplaced.Add(item); }
        items = items.Except(invalid).ToList();
        foreach (var item in items.Where(x => x.Meeting))
        {
            int? a = Minutes(item.From), b = Minutes(item.To);
            if (a is null || b is null || b <= a) { problems.Add($"Нарада «{item.Title}»: перевір час."); unplaced.Add(item); continue; }
            blocks.Add(new(item, a.Value, b.Value));
            if (a < start || b > end) problems.Add($"Нарада «{item.Title}» частково або повністю поза робочим днем.");
        }
        foreach (var block in blocks)
            if (blocks.Any(x => x != block && x.Start < block.End && x.End > block.Start)) problems.Add($"Нарада «{block.Item.Title}» перетинається з іншою нарадою.");
        bool Free(int a, int b) => a >= floor && b <= end && !blocks.Any(x => a < x.End && b > x.Start);
        bool Expired(WorkItem item) => day.Date == now.Date && Minutes(item.To) is int finish && finish <= floor;
        foreach (var item in items.Where(x => !x.Meeting && (x.From.Length > 0 || x.To.Length > 0)))
        {
            int? a = Minutes(item.From), b = Minutes(item.To);
            if (a is null || b is null || b <= a) { problems.Add($"«{item.Title}»: вкажи початок і завершення."); unplaced.Add(item); continue; }
            // Expired fixed tasks become flexible for today instead of staying in the past.
            if (Expired(item)) continue;
            int actualStart = a.Value, actualEnd = b.Value;
            if (actualStart < start || actualEnd > end || blocks.Any(x => actualStart < x.End && actualEnd > x.Start)) { problems.Add($"«{item.Title}»: заданий час перетинається з іншою справою або виходить за робочий день."); unplaced.Add(item); }
            else blocks.Add(new(item, actualStart, actualEnd));
        }
        var flexible = items.Where(x => !x.Meeting && ((x.From.Length == 0 && x.To.Length == 0) || Expired(x))).ToList();
        int Duration(WorkItem item) => Expired(item) && Minutes(item.From) is int a && Minutes(item.To) is int b && b > a ? b - a : item.Duration;
        if (keepReservations)
        {
            foreach (var reserved in plan.Reservations.OrderBy(x => x.Start))
            {
                var item = flexible.FirstOrDefault(x => x.Id == reserved.ItemId);
                if (item == null || blocks.Any(x => x.Item.Id == item.Id) || reserved.End <= floor || reserved.Start < start || reserved.End > end || reserved.End - reserved.Start != Duration(item)) continue;
                if (!blocks.Any(x => reserved.Start < x.End && reserved.End > x.Start)) blocks.Add(new(item, reserved.Start, reserved.End));
            }
        }
        foreach (var item in flexible.Where(x => x.Pinned.HasValue && !blocks.Any(b => b.Item.Id == x.Id)))
        {
            int a = item.Pinned!.Value;
            if (Free(a, a + Duration(item))) blocks.Add(new(item, a, a + Duration(item)));
        }
        void AddPause(TimeBlock block)
        {
            int e = block.End;
            if (plan.BreakMinutes > 0 && block.End - block.Start >= 40 && e >= floor && e + plan.BreakMinutes <= end && !blocks.Any(x => x.Start < e + plan.BreakMinutes && x.End > e))
                blocks.Add(new(new WorkItem { Id = "pause-" + block.Item.Id, Title = "Коротка пауза", Meeting = true }, e, e + plan.BreakMinutes));
        }
        foreach (var reserved in blocks.Where(x => !x.Item.Meeting).ToList()) AddPause(reserved);
        foreach (var item in flexible.Where(x => !blocks.Any(b => b.Item.Id == x.Id)).OrderBy(x => x.Priority == "Високий" ? 0 : x.Priority == "Низький" ? 2 : 1).ThenBy(x => plan.Items.IndexOf(x)))
        {
            int duration = Duration(item);
            int cursor = floor;
            foreach (var busy in blocks.OrderBy(x => x.Start))
            {
                if (busy.End <= cursor) continue;
                if (cursor + duration <= busy.Start) break;
                cursor = Math.Max(cursor, busy.End);
            }
            if (cursor + duration > end) { unplaced.Add(item); continue; }
            blocks.Add(new(item, cursor, cursor + duration));
            // Optional breaks never cause a task that fits without them to be rejected.
            AddPause(blocks.Last());
        }
        if (unplaced.Count > 0 && plan.BreakMinutes > 0)
        {
            var reduced = new DayPlan { Start = plan.Start, End = plan.End, Items = plan.Items, Reservations = plan.Reservations, BreakMinutes = 0 };
            var withoutPauses = Build(reduced, day, now, keepReservations);
            if (withoutPauses.Unplaced.Count < unplaced.Count) return withoutPauses;
        }
        return new(blocks.OrderBy(x => x.Start).ToList(), unplaced.DistinctBy(x => x.Id).ToList(), problems);
    }
}
