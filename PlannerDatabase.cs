using Microsoft.Data.Sqlite;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DailyPlanner;

public sealed class PlannerDatabase
{
    private readonly string _connectionString;
    public string DataDirectory { get; }

    public PlannerDatabase(string? dataDirectory = null)
    {
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory)))[..16].ToLowerInvariant();
        var folder = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyPlanner", identity);
        Directory.CreateDirectory(folder);
        DataDirectory = folder;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "planner.db") }.ToString();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS entries (
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              day TEXT NOT NULL,
              title TEXT NOT NULL,
              start TEXT NOT NULL,
              finish TEXT NOT NULL,
              priority TEXT NOT NULL,
              completed INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS idx_entries_day ON entries(day, start, id);
            CREATE TABLE IF NOT EXISTS day_plans(day TEXT PRIMARY KEY, payload TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS settings(name TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS plan_versions (
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              day TEXT NOT NULL,
              saved_at TEXT NOT NULL,
              payload TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_plan_versions_day ON plan_versions(day, id DESC);
            """;
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<PlannerEntry> GetEntries(DateOnly day)
    {
        var result = new List<PlannerEntry>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, title, start, finish, priority, completed FROM entries WHERE day = $day ORDER BY start, id";
        command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd"));
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new PlannerEntry
            {
                Id = reader.GetInt64(0),
                Title = reader.GetString(1),
                Start = reader.GetString(2),
                End = reader.GetString(3),
                Priority = reader.GetString(4),
                IsCompleted = reader.GetInt64(5) == 1
            });
        }
        return result;
    }

    public DayPlan LoadDay(DateTime day)
    {
        using var connection = Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS day_plans(day TEXT PRIMARY KEY, payload TEXT NOT NULL)";
        create.ExecuteNonQuery();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT payload FROM day_plans WHERE day=$day";
        query.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd"));
        if (query.ExecuteScalar() is string json) return ReadPlan(json);
        return new DayPlan { Start = GetSetting("default-start") ?? "09:00", End = GetSetting("default-end") ?? "18:00", BreakMinutes = int.TryParse(GetSetting("default-breaks"), out int breaks) ? Math.Clamp(breaks, 0, 30) : 0, Items = GetEntries(DateOnly.FromDateTime(day)).Select(x => new WorkItem { Title = x.Title, From = x.Start, To = x.End, Priority = x.Priority, Done = x.IsCompleted, Duration = Math.Max(1, (PlannerEngine.Minutes(x.End) ?? 570) - (PlannerEngine.Minutes(x.Start) ?? 540)) }).ToList() };
    }

    public void SaveDay(DateTime day, DayPlan plan, bool recordHistory = true)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        Save(connection, transaction, day, plan, recordHistory);
        transaction.Commit();
    }

    static void Save(SqliteConnection connection, SqliteTransaction transaction, DateTime day, DayPlan plan, bool recordHistory = true)
    {
        string key = day.ToString("yyyy-MM-dd"), payload = JsonSerializer.Serialize(plan);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT payload FROM day_plans WHERE day=$day";
        command.Parameters.AddWithValue("$day", key);
        var previous = command.ExecuteScalar() as string;
        if (previous == payload) return;
        if (previous != null && recordHistory)
        {
            command.CommandText = "INSERT INTO plan_versions(day,saved_at,payload) VALUES($day,$at,$previous)";
            command.Parameters.AddWithValue("$at", DateTimeOffset.Now.ToString("O"));
            command.Parameters.AddWithValue("$previous", previous);
            command.ExecuteNonQuery();
        }
        command.CommandText = "INSERT INTO day_plans(day,payload) VALUES($day,$payload) ON CONFLICT(day) DO UPDATE SET payload=excluded.payload";
        command.Parameters.AddWithValue("$payload", payload);
        command.ExecuteNonQuery();
        command.CommandText = "DELETE FROM plan_versions WHERE day=$day AND id NOT IN (SELECT id FROM plan_versions WHERE day=$day ORDER BY id DESC LIMIT 100)";
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<PlanVersion> GetVersions(DateTime day)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,saved_at,payload FROM plan_versions WHERE day=$day ORDER BY id DESC";
        command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd"));
        using var reader = command.ExecuteReader();
        var result = new List<PlanVersion>();
        while (reader.Read())
        {
            try { result.Add(new(reader.GetInt64(0), DateTimeOffset.Parse(reader.GetString(1)), ReadPlan(reader.GetString(2)))); }
            catch (Exception e) when (e is JsonException or InvalidDataException) { /* Keep damaged rows intact; expose the remaining recoverable versions. */ }
        }
        return result;
    }

    public void SaveDays(DateTime firstDay, DayPlan first, DateTime secondDay, DayPlan second)
    {
        if (firstDay.Date == secondDay.Date) throw new ArgumentException("Дні мають відрізнятися.");
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        Save(connection, transaction, firstDay, first);
        Save(connection, transaction, secondDay, second);
        transaction.Commit();
    }

    public void Backup(string destination)
    {
        if (Path.GetFullPath(destination).Equals(Path.GetFullPath(Path.Combine(DataDirectory, "planner.db")), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Оберіть інший файл для резервної копії.");
        var targetPath = Path.GetFullPath(destination);
        var temporary = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var source = Open())
            using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = temporary, Pooling = false }.ToString()))
            { target.Open(); source.BackupDatabase(target); }
            File.Move(temporary, targetPath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static DayPlan ReadPlan(string json)
    {
        var plan = JsonSerializer.Deserialize<DayPlan>(json);
        if (plan == null || plan.Items == null || plan.Reservations == null || plan.Start == null || plan.End == null)
            throw new InvalidDataException("Збережений план має невірний формат. Порожній план не буде записаний замість нього.");
        if (plan.Items.Any(x => x == null || x.Id == null || x.Title == null || x.Notes == null || x.Project == null || x.From == null || x.To == null || x.Checklist == null || x.Checklist.Any(step => step == null || step.Title == null)))
            throw new InvalidDataException("Збережена задача має невірний формат. Скористайтеся резервною копією.");
        if (plan.Items.Select(x => x.Id).Distinct().Count() != plan.Items.Count || plan.Reservations.Any(x => x == null || x.ItemId == null))
            throw new InvalidDataException("Збережений план містить некоректні ідентифікатори задач.");
        foreach (var item in plan.Items)
            if (PlannerEngine.Minutes(item.From) is int from && PlannerEngine.Minutes(item.To) is int to && to > from) item.Duration = to - from;
        return plan;
    }

    public void EnsureDailyBackup()
    {
        var folder = Path.Combine(DataDirectory, "Backups"); Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"planner-{DateTime.Today:yyyy-MM-dd}.db");
        if (!File.Exists(target)) Backup(target);
        // Retention applies only to our own generated daily backup names.
        foreach (var file in Directory.EnumerateFiles(folder, "planner-????-??-??.db").OrderByDescending(Path.GetFileName).Skip(14)) File.Delete(file);
    }

    public static IReadOnlyDictionary<DateTime, DayPlan> ReadBackup(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open(); using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check";
        if (command.ExecuteScalar()?.ToString() != "ok") throw new InvalidDataException("Резервна копія пошкоджена.");
        command.CommandText = "SELECT day,payload FROM day_plans ORDER BY day";
        using var reader = command.ExecuteReader(); var plans = new Dictionary<DateTime, DayPlan>();
        while (reader.Read())
        {
            if (!DateTime.TryParseExact(reader.GetString(0), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) throw new InvalidDataException("Невірна дата в резервній копії.");
            var plan = ReadPlan(reader.GetString(1));
            plans.Add(date, plan);
        }
        return plans;
    }

    public void ImportDays(IReadOnlyDictionary<DateTime, DayPlan> plans)
    {
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        foreach (var (date, plan) in plans) Save(connection, transaction, date, plan);
        transaction.Commit();
    }

    public IReadOnlyList<DateTime> GetPlannedDays()
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT day FROM day_plans UNION SELECT day FROM entries ORDER BY day DESC";
        using var reader = command.ExecuteReader(); var result = new List<DateTime>();
        while (reader.Read()) if (DateTime.TryParseExact(reader.GetString(0), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day)) result.Add(day);
        return result;
    }

    public string? GetSetting(string name)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM settings WHERE name=$name";
        command.Parameters.AddWithValue("$name", name);
        return command.ExecuteScalar() as string;
    }
    public void SetSetting(string name, string value)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO settings(name,value) VALUES($name,$value) ON CONFLICT(name) DO UPDATE SET value=excluded.value";
        command.Parameters.AddWithValue("$name", name); command.Parameters.AddWithValue("$value", value); command.ExecuteNonQuery();
    }

    public void Add(DateOnly day, string title, string start, string end, string priority)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO entries(day, title, start, finish, priority, completed) VALUES($day, $title, $start, $finish, $priority, 0)";
        command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$start", start);
        command.Parameters.AddWithValue("$finish", end);
        command.Parameters.AddWithValue("$priority", priority);
        command.ExecuteNonQuery();
    }

    public void Complete(long id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE entries SET completed = 1 WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Delete(long id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM entries WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}

public sealed record PlanVersion(long Id, DateTimeOffset SavedAt, DayPlan Plan);
