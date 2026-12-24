namespace ApplicationTracker;

/// <summary>Invented applications for trying the app out. The days count back from today.</summary>
public static class DemoData
{
    public static void Fill(Database database)
    {
        Add(database, "Moosgrund Software", "Apprentice software developer", "Kassel", ("planned", 1));
        Add(database, "Lampenhof Digital", "Apprentice software developer", "Bremen", ("planned", 4));
        Add(database, "Zwirbelwind Apps", "Apprentice software developer", "Ulm", ("sent", 3));
        Add(database, "Dachsbau Networks", "Apprentice IT specialist", "Erfurt", ("planned", 12), ("sent", 9));
        Add(database, "Pfefferturm Systems", "Apprentice software developer", "Mainz", ("sent", 16));
        Add(database, "Kranichtal IT", "Apprentice software developer", "Rostock", ("sent", 21), ("interview", 6));
        Add(database, "Wolkenkeller Hosting", "Apprentice IT specialist", "Trier",
            ("planned", 40), ("sent", 38), ("interview", 24), ("offer", 2));
        Add(database, "Ofenrohr Data", "Apprentice data analyst", "Jena", ("sent", 30), ("rejected", 11));
    }

    private static void Add(
        Database database, string company, string position, string city, params (string Status, int DaysAgo)[] changes)
    {
        var id = 0;
        foreach (var (status, daysAgo) in changes)
        {
            var input = new ApplicationInput(
                company, position, city, "https://example.com/jobs", "Invented example.",
                status, Rules.Today.AddDays(-daysAgo));
            // The first change creates the application, the others move it to the next status.
            if (id == 0) id = database.Create(input);
            else database.Update(id, input);
        }
    }
}
