using Microsoft.Data.Sqlite;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DailyPlanner;

public sealed class PlannerDatabase
{
    private readonly string _connectionString;

    public PlannerDatabase()
    {
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory)))[..16].ToLowerInvariant();
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DailyPlanner", identity);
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
