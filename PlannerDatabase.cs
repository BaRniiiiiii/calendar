using Microsoft.Data.Sqlite;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DailyPlanner;

public sealed class PlannerDatabase
{
    private readonly string _connectionString;

    public PlannerDatabase(string? dataDirectory = null)
    {
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory)))[..16].ToLowerInvariant();
        var folder = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyPlanner", identity);
        Directory.CreateDirectory(folder);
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
        if (query.ExecuteScalar() is string json) return System.Text.Json.JsonSerializer.Deserialize<DayPlan>(json) ?? new();
        return new DayPlan { Items = GetEntries(DateOnly.FromDateTime(day)).Select(x => new WorkItem { Title = x.Title, From = x.Start, To = x.End, Priority = x.Priority, Done = x.IsCompleted, Duration = Math.Max(1, (PlannerEngine.Minutes(x.End) ?? 570) - (PlannerEngine.Minutes(x.Start) ?? 540)) }).ToList() };
    }

    public void SaveDay(DateTime day, DayPlan plan)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO day_plans(day,payload) VALUES($day,$payload) ON CONFLICT(day) DO UPDATE SET payload=excluded.payload";
        command.Parameters.AddWithValue("$day", day.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$payload", System.Text.Json.JsonSerializer.Serialize(plan));
        command.ExecuteNonQuery();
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
