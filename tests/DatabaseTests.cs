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
        using var command = connection.CreateCommand();
        command.CommandText = "DROP TABLE status_changes";
        command.ExecuteNonQuery();

        Assert.ThrowsExactly<SqliteException>(() =>
            database.Create(new ApplicationInput("Example Software", "Apprentice", Status: "sent")));

        command.CommandText = "SELECT COUNT(*) FROM applications";
        Assert.AreEqual(0L, command.ExecuteScalar());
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
