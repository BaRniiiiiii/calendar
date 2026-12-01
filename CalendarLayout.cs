namespace DailyPlanner;

public sealed record CalendarLane(TimeBlock Block, int Column, int Columns);

public static class CalendarLayout
{
    // All events in an overlapping group share the same column grid. Pairwise
    // overlap counts alone assign conflicting columns for chained meetings.
    public static IReadOnlyList<CalendarLane> Arrange(IEnumerable<TimeBlock> blocks)
    {
        var result = new List<CalendarLane>();
        var group = new List<(TimeBlock Block, int Column)>();
        var laneEnds = new List<int>();
        int groupEnd = int.MinValue;
        void Flush()
        {
            result.AddRange(group.Select(x => new CalendarLane(x.Block, x.Column, laneEnds.Count)));
            group.Clear(); laneEnds.Clear();
        }
        foreach (var block in blocks.OrderBy(x => x.Start).ThenByDescending(x => x.End))
        {
            if (block.Start >= groupEnd) Flush();
            int column = laneEnds.FindIndex(end => end <= block.Start);
            if (column < 0) { column = laneEnds.Count; laneEnds.Add(block.End); }
            else laneEnds[column] = block.End;
            group.Add((block, column)); groupEnd = Math.Max(groupEnd, block.End);
        }
        Flush();
        return result;
    }
}
