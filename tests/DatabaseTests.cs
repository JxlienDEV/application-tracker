using Microsoft.Data.Sqlite;

namespace ApplicationTracker.Tests;

[TestClass]
public class DatabaseTests
{
    [TestMethod]
    public void KeepsApplicationsInTheFileAfterARestart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"application-tracker-{Guid.NewGuid()}.db");
        try
        {
            using (var database = new Database(path))
            {
                database.Create(new ApplicationInput("Example Software", "Apprentice", Status: "sent"));
            }
            using (var database = new Database(path))
            {
                Assert.AreEqual("Example Software", database.List().Single().Company);
            }
        }
        finally
        {
            // Closed connections stay in a pool for reuse. Windows cannot delete the file before they are gone.
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [TestMethod]
    public void SavesNothingWhenTheHistoryCannotBeWritten()
    {
        var name = Guid.NewGuid().ToString();
        using var database = new Database(name, inMemory: true);
        using var connection = new SqliteConnection($"Data Source={name};Mode=Memory;Cache=Shared");
        connection.Open();
        var input = new ApplicationInput("Example Software", "Apprentice", Status: "sent");
        var id = database.Create(input);
        // From here on, the database refuses every new history entry.
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER refuse BEFORE INSERT ON status_changes
            BEGIN SELECT RAISE(ABORT, 'refused by the test'); END
            """;
        command.ExecuteNonQuery();

        Assert.ThrowsExactly<SqliteException>(() => database.Create(input));
        Assert.ThrowsExactly<SqliteException>(() => database.Update(id, input with { Status = "offer" }));

        // The failed Create added no application and the failed Update left the status as it was.
        Assert.AreEqual("sent", database.List().Single().Status);
    }

    [TestMethod]
    public void DemoDataFollowsTheRules()
    {
        using var database = new Database(Guid.NewGuid().ToString(), inMemory: true);
        DemoData.Fill(database);

        foreach (var item in database.List())
        {
            var days = database.Find(item.Id)!.History.Select(change => change.Day).ToList();
            CollectionAssert.AreEqual(days.Order().ToList(), days);
            Assert.IsNull(Rules.FindError(new ApplicationInput(
                item.Company, item.Position, item.City, item.Link, item.Notes, item.Status, days[^1])));
        }
    }
}
