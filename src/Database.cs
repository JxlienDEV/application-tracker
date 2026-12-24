using Microsoft.Data.Sqlite;

namespace ApplicationTracker;

public record JobApplication(
    int Id, string Company, string Position, string City, string Link, string Notes,
    string Status, DateOnly Created, int DaysSinceChange);

public record StatusChange(string Status, DateOnly Day);

public record ApplicationDetails(JobApplication Application, List<StatusChange> History);

public record Statistics(Dictionary<string, int> Counts, double? AverageDaysToAnswer, List<string> Waiting);

/// <summary>All SQL of the app. Values are always parameters ($name), never part of the SQL text.</summary>
public sealed class Database : IDisposable
{
    private const string CreateTables = """
        CREATE TABLE IF NOT EXISTS applications (
            -- AUTOINCREMENT never gives the id of a deleted application to a new one.
            id       INTEGER PRIMARY KEY AUTOINCREMENT,
            company  TEXT NOT NULL,
            position TEXT NOT NULL,
            city     TEXT NOT NULL,
            link     TEXT NOT NULL,
            notes    TEXT NOT NULL,
            status   TEXT NOT NULL,
            created  TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS status_changes (
            id             INTEGER PRIMARY KEY,
            application_id INTEGER NOT NULL REFERENCES applications (id) ON DELETE CASCADE,
            status         TEXT NOT NULL,
            day            TEXT NOT NULL
        );
        """;

    // The day of the last change is not stored in applications, so it comes from the history.
    private const string SelectApplications = """
        SELECT a.id, a.company, a.position, a.city, a.link, a.notes, a.status, a.created,
               CAST(julianday($today) - julianday(MAX(c.day)) AS INTEGER) AS days_since_change
        FROM applications AS a
        JOIN status_changes AS c ON c.application_id = a.id
        """;

    private const string LastChange = "(SELECT MAX(id) FROM status_changes WHERE application_id = $id)";

    private readonly string connectionString;
    private readonly SqliteConnection keepOpen;

    /// <param name="name">The path of the database file, or any name for a database in memory.</param>
    /// <param name="inMemory">True keeps everything in memory, so it is gone after the end.</param>
    public Database(string name, bool inMemory = false)
    {
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = name,
            Mode = inMemory ? SqliteOpenMode.Memory : SqliteOpenMode.ReadWriteCreate,
            // Without a shared cache every connection would get its own empty database in memory.
            Cache = inMemory ? SqliteCacheMode.Shared : SqliteCacheMode.Default,
            ForeignKeys = true,
        }.ToString();

        // A database in memory is deleted with its last connection, so this one stays open.
        keepOpen = Open();
        using var command = Command(keepOpen, CreateTables);
        command.ExecuteNonQuery();
    }

    public void Dispose() => keepOpen.Dispose();

    public List<JobApplication> List()
    {
        using var connection = Open();
        using var command = Command(connection,
            SelectApplications + " GROUP BY a.id ORDER BY MAX(c.day) DESC, a.id DESC",
            ("$today", Rules.Today));
        using var reader = command.ExecuteReader();

        var applications = new List<JobApplication>();
        while (reader.Read()) applications.Add(ReadApplication(reader));
        return applications;
    }

    /// <summary>Returns one application with its history, or null if the id does not exist.</summary>
    public ApplicationDetails? Find(int id)
    {
        using var connection = Open();
        using var command = Command(connection,
            SelectApplications + " WHERE a.id = $id GROUP BY a.id",
            ("$today", Rules.Today), ("$id", id));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var application = ReadApplication(reader);

        return new ApplicationDetails(application, ReadHistory(connection, id));
    }

    /// <summary>Saves a new application with its first history entry and returns the new id.</summary>
    public int Create(ApplicationInput input)
    {
        using var connection = Open();
        // Without Commit, for example after an error, neither of the two tables changes.
        using var transaction = connection.BeginTransaction();

        using var insert = Command(connection, """
            INSERT INTO applications (company, position, city, link, notes, status, created)
            VALUES ($company, $position, $city, $link, $notes, $status, $created)
            RETURNING id
            """,
            ("$company", input.Company), ("$position", input.Position), ("$city", input.City),
            ("$link", input.Link), ("$notes", input.Notes), ("$status", input.Status),
            ("$created", Rules.Today));
        var id = Convert.ToInt32(insert.ExecuteScalar());

        AddStatusChange(connection, id, input);
        transaction.Commit();
        return id;
    }

    /// <summary>
    /// Changes an application. A different status also gets a new history entry.
    /// With the same status, a day corrects the last entry.
    /// </summary>
    /// <returns>A message if the day does not fit the history. An unknown id changes nothing.</returns>
    public string? Update(int id, ApplicationInput input)
    {
        using var connection = Open();
        // Only one transaction can write at a time. Reading the history inside it means that
        // no other request can change the history between the check and the update.
        using var transaction = connection.BeginTransaction();

        var history = ReadHistory(connection, id);
        if (history.Count == 0) return null;
        var error = Rules.FindOrderError(input, history);
        if (error is not null) return error;

        using var update = Command(connection, """
            UPDATE applications
            SET company = $company, position = $position, city = $city,
                link = $link, notes = $notes, status = $status
            WHERE id = $id
            """,
            ("$company", input.Company), ("$position", input.Position), ("$city", input.City),
            ("$link", input.Link), ("$notes", input.Notes), ("$status", input.Status),
            ("$id", id));
        update.ExecuteNonQuery();

        if (input.Status != history[^1].Status) AddStatusChange(connection, id, input);
        else if (input.Day is not null)
        {
            using var correct = Command(connection, "UPDATE status_changes SET day = $day WHERE id = " + LastChange,
                ("$day", input.Day), ("$id", id));
            correct.ExecuteNonQuery();
        }
        transaction.Commit();
        return null;
    }

    /// <summary>Removes the last history entry and goes back to the status before it.</summary>
    /// <returns>A message if there is no status to go back to. An unknown id changes nothing.</returns>
    public string? UndoLastChange(int id)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        var history = ReadHistory(connection, id);
        if (history.Count == 0) return null;
        if (history.Count == 1) return "The first status cannot be undone.";

        using var delete = Command(connection, "DELETE FROM status_changes WHERE id = " + LastChange, ("$id", id));
        delete.ExecuteNonQuery();
        using var update = Command(connection, "UPDATE applications SET status = $status WHERE id = $id",
            ("$status", history[^2].Status), ("$id", id));
        update.ExecuteNonQuery();

        transaction.Commit();
        return null;
    }

    /// <summary>Deletes an application. ON DELETE CASCADE removes its history as well.</summary>
    /// <returns>False if the id does not exist.</returns>
    public bool Delete(int id)
    {
        using var connection = Open();
        using var command = Command(connection, "DELETE FROM applications WHERE id = $id", ("$id", id));
        return command.ExecuteNonQuery() == 1;
    }

    public Statistics GetStatistics()
    {
        using var connection = Open();
        using var countCommand = Command(connection, "SELECT status, COUNT(*) FROM applications GROUP BY status");
        using var reader = countCommand.ExecuteReader();

        // GROUP BY leaves out statuses without applications, so every status starts with 0.
        var counts = Rules.Statuses.ToDictionary(status => status, _ => 0);
        while (reader.Read()) counts[reader.GetString(0)] = reader.GetInt32(1);

        // Joins the history with itself: every "sent" with the answers that came after it.
        // The inner query gives the days per application, the outer one their average.
        using var averageCommand = Command(connection, """
            SELECT AVG(days) FROM (
                SELECT julianday(MIN(answer.day)) - julianday(MIN(sent.day)) AS days
                FROM status_changes AS sent
                JOIN status_changes AS answer
                  ON answer.application_id = sent.application_id AND answer.id > sent.id
                WHERE sent.status = 'sent' AND answer.status IN ('interview', 'offer', 'rejected')
                GROUP BY sent.application_id
            )
            """);
        // The average of no rows is NULL in SQL, which arrives here as DBNull.
        var average = averageCommand.ExecuteScalar() as double?;
        return new Statistics(counts, average, ListWaiting(connection));
    }

    /// <summary>Companies that have not answered for two weeks, the longest wait first.</summary>
    private static List<string> ListWaiting(SqliteConnection connection)
    {
        using var command = Command(connection, $"""
            SELECT company FROM ({SelectApplications} GROUP BY a.id)
            WHERE status = 'sent' AND days_since_change >= 14
            ORDER BY days_since_change DESC
            """,
            ("$today", Rules.Today));
        using var reader = command.ExecuteReader();
        var companies = new List<string>();
        while (reader.Read()) companies.Add(reader.GetString(0));
        return companies;
    }

    private static List<StatusChange> ReadHistory(SqliteConnection connection, int id)
    {
        using var command = Command(connection,
            "SELECT status, day FROM status_changes WHERE application_id = $id ORDER BY id",
            ("$id", id));
        using var reader = command.ExecuteReader();
        var history = new List<StatusChange>();
        while (reader.Read()) history.Add(new StatusChange(reader.GetString(0), reader.GetFieldValue<DateOnly>(1)));
        return history;
    }

    private static void AddStatusChange(SqliteConnection connection, int id, ApplicationInput input)
    {
        using var command = Command(connection,
            "INSERT INTO status_changes (application_id, status, day) VALUES ($id, $status, $day)",
            ("$id", id), ("$status", input.Status), ("$day", input.Day ?? Rules.Today));
        command.ExecuteNonQuery();
    }

    private static JobApplication ReadApplication(SqliteDataReader reader) => new(
        reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
        reader.GetString(4), reader.GetString(5), reader.GetString(6),
        reader.GetFieldValue<DateOnly>(7), reader.GetInt32(8));

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    private static SqliteCommand Command(
        SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }
}
