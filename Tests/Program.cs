using DailyPlanner;
using System.Text.Json;

if (args.Length == 2 && args[0] == "--instance-probe")
{
    using var probe = new SingleInstance(args[1]);
    Environment.ExitCode = probe.IsPrimary ? 2 : probe.ActivateExisting() ? 0 : 3;
    return;
}

var today = new DateTime(2026, 12, 1);
var tomorrow = today.AddDays(1);
int checks = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
WorkItem Task(string title, int duration, string priority = "Середній") => new() { Title = title, Duration = duration, Priority = priority };
Schedule Build(DayPlan plan) => PlannerEngine.Build(plan, tomorrow, today.AddHours(14));

var plan = new DayPlan { Start = "17:00", End = "18:00", Items = new() { Task("A", 40), Task("B", 20) } };
Check(Build(plan).Blocks.Last().End == 1080 && Build(plan).Unplaced.Count == 0, "Last 60 minutes are fully usable");
plan.Items.Add(Task("C", 1)); Check(Build(plan).Unplaced.Count == 1, "Only actual overflow is rejected");
plan = new() { Items = new() { Task("Low", 20, "Низький"), Task("High", 20, "Високий"), new() { Title = "Meeting", Meeting = true, From = "09:00", To = "10:00" } } };
Check(Build(plan).Blocks[1].Item.Title == "High", "Priority after meeting");
plan.Items[0].Pinned = 660; Check(Build(plan).Blocks.Any(x => x.Item.Title == "Low" && x.Start == 660), "Manual placement");
plan.Items[1].Done = true; Check(Build(plan).Blocks.All(x => x.Item.Title != "High"), "Done tasks release time");
plan = new() { Items = new() { new() { Title = "Expired", From = "09:00", To = "09:20", Duration = 20 } } };
var before = JsonSerializer.Serialize(plan);
Check(PlannerEngine.Build(plan, today, today.AddHours(14).AddMinutes(50)).Blocks.Single().Start == 890, "Expired task moves to actual time");
Check(JsonSerializer.Serialize(plan) == before, "Scheduling never silently edits user input");
plan = new() { Items = new() { Task("Active", 20), Task("Next", 20) } };
var initial = PlannerEngine.Build(plan, today, today.AddHours(14));
plan.Reservations = initial.Blocks.Select(x => new TimeReservation(x.Item.Id, x.Start, x.End)).ToList();
var ticking = PlannerEngine.Build(plan, today, today.AddHours(14).AddMinutes(10), true);
Check(ticking.Blocks[0].Start == 840 && ticking.Blocks[0].End == 860 && ticking.Blocks[1].Start == 860, "Clock tick keeps active and future reservations stable");
var elapsed = PlannerEngine.Build(plan, today, today.AddHours(14).AddMinutes(25), true);
Check(elapsed.Blocks.Single(x => x.Item.Title == "Active").Start == 880, "Unfinished expired task moves behind preserved upcoming work");
Check(elapsed.Blocks.All(x => x.End > 865), "Unfinished tasks never stay wholly in the past");
plan = new() { Items = new() { new() { Title = "Fixed", From = "14:00", To = "14:20", Duration = 20 } } };
Check(PlannerEngine.Build(plan, today, today.AddHours(14).AddMinutes(10)).Blocks.Single().End == 860, "Fixed task end does not drift while its interval is active");
var budget = PlannerEngine.Budget(plan, PlannerEngine.Build(plan, today, today.AddHours(14).AddMinutes(10)), today, today.AddHours(14).AddMinutes(10));
Check(budget.FreeMinutes == 220 && budget.LongestGap == 220, "Time budget counts actual remaining free intervals");
plan = new() { Start = "17:00", End = "18:00", BreakMinutes = 5, Items = new() { Task("A", 40), Task("B", 20) } };
Check(Build(plan).Unplaced.Count == 0, "Optional breaks yield to tasks");
var withBreaks = new DayPlan { BreakMinutes = 5, Items = new() { Task("Intensive", 40), Task("Following", 20) } };
var firstWithBreaks = PlannerEngine.Build(withBreaks, today, today.AddHours(9));
withBreaks.Reservations = firstWithBreaks.Blocks.Where(x => !x.Item.Meeting).Select(x => new TimeReservation(x.Item.Id, x.Start, x.End)).ToList();
Check(PlannerEngine.Build(withBreaks, today, today.AddHours(9).AddMinutes(1), true).Blocks.Any(x => x.Item.Id.StartsWith("pause-")), "Optional pause survives clock refresh");
plan.Start = "nonsense"; Check(Build(plan).Problems.Count > 0 && Build(plan).Blocks.Count == 0, "Invalid work hours are visible");
plan = new() { Items = new() { Task("Invalid", -5), Task("Valid", 20) } };
Check(Build(plan).Unplaced.Count == 1 && Build(plan).Blocks.Single().End == 560, "Negative durations cannot create fake free time");
Check(PlannerEngine.Minutes("9:05") == 545 && PlannerEngine.Minutes("25:00") == null, "Friendly time parsing with range validation");

var random = new Random(142);
var tick = TimeSpan.Zero;
var focus = new FocusClock(() => tick);
focus.Start("A"); tick += TimeSpan.FromSeconds(90);
Check(focus.Checkpoint().TotalSeconds == 90, "Focus checkpoint records elapsed work");
tick += TimeSpan.FromSeconds(30); Check(focus.Stop().TotalSeconds == 30 && focus.ItemId == null, "Focus pause records only time since checkpoint");
tick += TimeSpan.FromHours(2); Check(focus.Elapsed == TimeSpan.Zero, "Paused focus never counts idle time");
focus.Start("B"); tick += TimeSpan.FromSeconds(7); Check(focus.Stop().TotalSeconds == 7, "New focus starts a separate elapsed interval");
for (int sample = 0; sample < 300; sample++)
{
    plan = new() { Start = "09:00", End = "18:00", BreakMinutes = sample % 2 * 5 };
    plan.Items.Add(new() { Title = "Meeting", Meeting = true, From = "12:00", To = "13:00" });
    for (int i = 0; i < 18; i++) plan.Items.Add(Task("Task " + i, random.Next(1, 90), new[] { "Високий", "Середній", "Низький" }[random.Next(3)]));
    var result = Build(plan);
    var ordered = result.Blocks.OrderBy(x => x.Start).ToList();
    if (ordered.Any(x => x.Start < 540 || x.End > 1080 || x.End <= x.Start)) throw new Exception("Invalid boundaries");
    for (int i = 1; i < ordered.Count; i++) if (ordered[i].Start < ordered[i - 1].End) throw new Exception("Overlap");
    var tasks = result.Blocks.Where(x => !x.Item.Meeting).Select(x => x.Item.Id).Concat(result.Unplaced.Select(x => x.Id)).ToList();
    if (tasks.Count != 18 || tasks.Distinct().Count() != 18) throw new Exception("Missing or duplicate task");
}
Check(true, "300 varied days: no overlap, loss, duplicate or out-of-day block");

var folder = Path.Combine(Path.GetTempPath(), "DailyPlanner-check-" + Guid.NewGuid().ToString("N"));
using (var primary = new SingleInstance(folder))
{
    Check(primary.IsPrimary, "First app instance owns its workspace");
    using var activated = new ManualResetEventSlim();
    _ = primary.ListenAsync(() => activated.Set());
    var process = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    process.ArgumentList.Add("--instance-probe"); process.ArgumentList.Add(folder);
    using var child = System.Diagnostics.Process.Start(process)!;
    Check(child.WaitForExit(5000) && child.ExitCode == 0 && activated.Wait(1000), "Second process activates first instance instead of editing same database");
    using var independent = new SingleInstance(folder + "-independent");
    Check(independent.IsPrimary, "Independent app copy can run separately");
}
Directory.CreateDirectory(folder);
try
{
    var database = new PlannerDatabase(folder);
    plan = new() { Items = new() { Task("Keep me", 20) } }; plan.Items[0].Notes = "Preserve notes";
    database.SaveDay(today, plan); database.SaveDay(today, plan);
    Check(database.GetVersions(today).Count == 0, "Identical saves do not spam history");
    plan.Items[0].Title = "Changed"; database.SaveDay(today, plan);
    Check(database.GetVersions(today).Single().Plan.Items.Single().Title == "Keep me", "Previous version is recoverable");
    plan.Items[0].TrackedSeconds = 15; database.SaveDay(today, plan, recordHistory: false);
    Check(database.GetVersions(today).Count == 1 && database.LoadDay(today).Items[0].TrackedSeconds == 15, "Timer checkpoints persist without spamming version history");
    Check(new PlannerDatabase(folder).LoadDay(today).Items.Single().Notes == "Preserve notes", "Reopening preserves notes");
    Check(database.LoadDay(tomorrow).Items.Count == 0, "Dates stay isolated");
    var source = new DayPlan(); var destination = new DayPlan { Items = plan.Items };
    database.SaveDays(today, source, tomorrow, destination);
    Check(database.LoadDay(today).Items.Count == 0 && database.LoadDay(tomorrow).Items.Count == 1, "Atomic move preserves destination task");
    var backup = Path.Combine(folder, "backup.db"); database.Backup(backup);
    var restored = Path.Combine(folder, "restored"); Directory.CreateDirectory(restored); File.Copy(backup, Path.Combine(restored, "planner.db"));
    Check(new PlannerDatabase(restored).LoadDay(tomorrow).Items.Single().Title == "Changed", "Backup opens as a real database");
    var read = PlannerDatabase.ReadBackup(backup);
    Check(read[tomorrow].Items.Single().Notes == "Preserve notes", "Backup reader preserves notes");
    database.ImportDays(new Dictionary<DateTime, DayPlan> { [today] = new() { Items = new() { Task("Restored", 12) } } });
    Check(database.LoadDay(today).Items.Single().Title == "Restored" && database.LoadDay(tomorrow).Items.Count == 1, "Restore merges selected dates without deleting other days");
    database.EnsureDailyBackup(); database.EnsureDailyBackup();
    Check(Directory.GetFiles(Path.Combine(folder, "Backups")).Length == 1, "Daily backup is idempotent");
    for (int i = 0; i < 110; i++) { destination.Items[0].Title = i.ToString(); database.SaveDay(tomorrow, destination); }
    Check(database.GetVersions(tomorrow).Count == 100, "History has a bounded retention limit");
    Check(database.GetPlannedDays().Count == 2, "Saved days index");
    var legacyFixed = new DayPlan { Items = new() { new() { Title = "Legacy interval", From = "14:00", To = "14:30", Duration = 7 } } };
    database.SaveDay(today, legacyFixed);
    Check(database.LoadDay(today).Items.Single().Duration == 30, "Old fixed intervals retain full duration when loaded and moved");
    using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "planner.db") }.ToString()))
    {
        connection.Open(); using var command = connection.CreateCommand();
        command.CommandText = "UPDATE day_plans SET payload='null' WHERE day=$day"; command.Parameters.AddWithValue("$day", today.ToString("yyyy-MM-dd")); command.ExecuteNonQuery();
    }
    bool rejected = false;
    try { database.LoadDay(today); } catch (InvalidDataException) { rejected = true; }
    Check(rejected, "Damaged plan is rejected rather than replaced with an empty plan");
}
finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true); }
Console.WriteLine($"{checks} checks passed.");
