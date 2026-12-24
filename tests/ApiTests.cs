using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;

namespace ApplicationTracker.Tests;

/// <summary>Starts the real server for every test, with its own empty database in memory.</summary>
[TestClass]
public class ApiTests
{
    private const string Applications = "/api/applications";

    private static readonly ApplicationInput Example =
        new("Example Software", "Apprentice", "Kassel", "https://example.com/jobs", "Call Ms. Example", "sent");

    private Database database = null!;
    private WebApplication app = null!;
    private HttpClient client = null!;

    [TestInitialize]
    public async Task StartServer()
    {
        database = new Database(Guid.NewGuid().ToString(), inMemory: true);
        // Port 0 lets the system choose a free port. That only works with the address, not with "localhost".
        app = Server.Create(database, "http://127.0.0.1:0");
        await app.StartAsync();
        client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Host = "localhost";
    }

    [TestCleanup]
    public async Task StopServer()
    {
        client.Dispose();
        await app.DisposeAsync();
        database.Dispose();
    }

    [TestMethod]
    public async Task CreatesAndReadsAnApplication()
    {
        var response = await client.PostAsJsonAsync(Applications, Example);
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);

        var details = await client.GetFromJsonAsync<ApplicationDetails>(response.Headers.Location);
        var expected = new JobApplication(
            1, "Example Software", "Apprentice", "Kassel", "https://example.com/jobs", "Call Ms. Example",
            "sent", Created: Rules.Today, DaysSinceChange: 0);
        Assert.AreEqual(expected, details!.Application);
        Assert.AreEqual(new StatusChange("sent", Rules.Today), details.History.Single());
    }

    [TestMethod]
    public async Task ListsTheLatestChangeFirst()
    {
        await Create(Example with { Company = "Older", Day = Rules.Today.AddDays(-12) });
        await Create(Example with { Company = "Newer", Day = Rules.Today.AddDays(-3) });

        var list = await client.GetFromJsonAsync<List<JobApplication>>(Applications);

        CollectionAssert.AreEqual(new[] { "Newer", "Older" }, list!.Select(item => item.Company).ToArray());
        CollectionAssert.AreEqual(new[] { 3, 12 }, list!.Select(item => item.DaysSinceChange).ToArray());
    }

    [TestMethod]
    public async Task WritesTheHistoryOnlyWhenTheStatusChanges()
    {
        var first = Rules.Today.AddDays(-20);
        var second = Rules.Today.AddDays(-5);
        var id = await Create(Example with { Day = first });

        await Change(id, Example with { City = "Ulm" });
        var details = await Change(id, Example with { City = "Ulm", Status = "interview", Day = second });

        Assert.AreEqual("Ulm", details.Application.City);
        Assert.AreEqual("interview", details.Application.Status);
        Assert.AreEqual(5, details.Application.DaysSinceChange);
        CollectionAssert.AreEqual(
            new[] { new StatusChange("sent", first), new StatusChange("interview", second) },
            details.History);
    }

    [TestMethod]
    public async Task RejectsAStatusChangeBeforeTheLastOne()
    {
        var id = await Create(Example with { Day = new DateOnly(2026, 3, 10) });

        var response = await client.PutAsJsonAsync($"{Applications}/{id}",
            Example with { Status = "offer", Day = new DateOnly(2026, 3, 9) });

        await AssertError(response, HttpStatusCode.BadRequest, 
            "The day cannot be before the change on 2026-03-10. If that day is wrong, correct it first.");
        Assert.HasCount(1, database.Find(id)!.History);
    }

    [TestMethod]
    public async Task UndoesAStatusPickedByMistake()
    {
        var sent = Rules.Today.AddDays(-20);
        var id = await Create(Example with { Day = sent });
        await Change(id, Example with { Status = "rejected" });

        var response = await client.DeleteAsync($"{Applications}/{id}/history/last");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var details = await response.Content.ReadFromJsonAsync<ApplicationDetails>();
        Assert.AreEqual("sent", details!.Application.Status);
        Assert.AreEqual(20, details.Application.DaysSinceChange);
        Assert.AreEqual(new StatusChange("sent", sent), details.History.Single());
        Assert.IsNull(database.GetStatistics().AverageDaysToAnswer);
    }

    [TestMethod]
    public async Task KeepsTheFirstStatus()
    {
        var id = await Create(Example);

        var response = await client.DeleteAsync($"{Applications}/{id}/history/last");

        await AssertError(response, HttpStatusCode.BadRequest, "The first status cannot be undone.");
        Assert.HasCount(1, database.Find(id)!.History);
    }

    [TestMethod]
    public async Task CorrectsTheDayOfTheLastChange()
    {
        var id = await Create(Example with { Status = "planned" });

        await Change(id, Example with { Status = "planned", Day = new DateOnly(2026, 3, 1) });
        await Change(id, Example with { Day = new DateOnly(2026, 3, 9) });
        var details = await Change(id, Example with { Day = new DateOnly(2026, 3, 5) });

        var expected = new[]
        {
            new StatusChange("planned", new DateOnly(2026, 3, 1)), new StatusChange("sent", new DateOnly(2026, 3, 5)),
        };
        CollectionAssert.AreEqual(expected, details.History);

        var tooEarly = await client.PutAsJsonAsync($"{Applications}/{id}", Example with { Day = new DateOnly(2026, 2, 28) });
        await AssertError(tooEarly, HttpStatusCode.BadRequest,
            "The day cannot be before the change on 2026-03-01. If that day is wrong, correct it first.");
        CollectionAssert.AreEqual(expected, database.Find(id)!.History);
    }

    [TestMethod]
    public async Task KeepsTheHistoryInOrderWhenRequestsArriveTogether()
    {
        for (var round = 0; round < 20; round++)
        {
            var id = await Create(Example with { Day = new DateOnly(2026, 1, 1) });

            // Whichever comes second: the offer is refused if the interview is already there.
            await Task.WhenAll(
                client.PutAsJsonAsync($"{Applications}/{id}",
                    Example with { Status = "interview", Day = new DateOnly(2026, 6, 1) }),
                client.PutAsJsonAsync($"{Applications}/{id}",
                    Example with { Status = "offer", Day = new DateOnly(2026, 2, 1) }));

            var days = database.Find(id)!.History.Select(change => change.Day).ToList();
            CollectionAssert.AreEqual(days.Order().ToList(), days);
        }
    }

    [TestMethod]
    public async Task DeletesTheHistoryTogetherWithTheApplication()
    {
        var id = await Create(Example with { Day = new DateOnly(2026, 3, 1) });
        await Change(id, Example with { Status = "offer", Day = new DateOnly(2026, 3, 5) });

        var response = await client.DeleteAsync($"{Applications}/{id}");

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.IsEmpty(database.List());
        // The average is calculated from the history alone, so it shows if any rows are left there.
        Assert.IsNull(database.GetStatistics().AverageDaysToAnswer);
    }

    [TestMethod]
    public async Task CalculatesStatistics()
    {
        // Answers after 10 and 21 days. The offer after the interview is not the first answer.
        var one = await Create(Example with { Day = new DateOnly(2026, 2, 20) });
        await Change(one, Example with { Status = "interview", Day = new DateOnly(2026, 3, 2) });
        await Change(one, Example with { Status = "offer", Day = new DateOnly(2026, 3, 30) });
        var two = await Create(Example with { Status = "planned", Day = new DateOnly(2026, 1, 1) });
        await Change(two, Example with { Day = new DateOnly(2026, 1, 10) });
        await Change(two, Example with { Status = "rejected", Day = new DateOnly(2026, 1, 31) });
        // Still waiting, so it must not change the average.
        await Create(Example with { Day = new DateOnly(2026, 1, 1) });

        var statistics = await client.GetFromJsonAsync<Statistics>("/api/statistics");

        Assert.AreEqual(15.5, statistics!.AverageDaysToAnswer);
        CollectionAssert.AreEquivalent(
            new Dictionary<string, int>
            {
                ["planned"] = 0, ["sent"] = 1, ["interview"] = 0, ["offer"] = 1, ["rejected"] = 1,
            },
            statistics.Counts);
    }

    [TestMethod]
    public async Task CountsFromTheFirstSending()
    {
        var id = await Create(Example with { Day = new DateOnly(2026, 1, 1) });
        await Change(id, Example with { Status = "planned", Day = new DateOnly(2026, 1, 2) });
        await Change(id, Example with { Day = new DateOnly(2026, 3, 1) });
        await Change(id, Example with { Status = "interview", Day = new DateOnly(2026, 3, 11) });

        Assert.AreEqual(69.0, database.GetStatistics().AverageDaysToAnswer);
    }

    [TestMethod]
    public async Task IgnoresAnswersBeforeTheSending()
    {
        var id = await Create(Example with { Status = "interview", Day = new DateOnly(2026, 1, 1) });
        await Change(id, Example with { Day = new DateOnly(2026, 1, 5) });

        Assert.IsNull(database.GetStatistics().AverageDaysToAnswer);
    }

    [TestMethod]
    public async Task ListsCompaniesWithoutAnAnswerForTwoWeeks()
    {
        await Create(Example with { Company = "13 days", Day = Rules.Today.AddDays(-13) });
        await Create(Example with { Company = "14 days", Day = Rules.Today.AddDays(-14) });
        await Create(Example with { Company = "30 days", Day = Rules.Today.AddDays(-30) });
        await Create(Example with { Company = "Not sent", Status = "planned", Day = Rules.Today.AddDays(-30) });
        await Create(Example with { Company = "Answered", Status = "rejected", Day = Rules.Today.AddDays(-30) });

        var statistics = await client.GetFromJsonAsync<Statistics>("/api/statistics");

        CollectionAssert.AreEqual(new[] { "30 days", "14 days" }, statistics!.Waiting);
    }

    [TestMethod]
    public async Task HasNoAverageWithoutAnswers()
    {
        await Create(Example);

        var statistics = await client.GetFromJsonAsync<Statistics>("/api/statistics");

        Assert.IsNull(statistics!.AverageDaysToAnswer);
    }

    [TestMethod]
    public async Task StoresAnSqlInjectionAttemptAsPlainText()
    {
        const string attack = "x'); DROP TABLE applications; --";
        var id = await Create(Example with { Company = attack });
        await Change(id, Example with { Company = attack, Status = "rejected" });

        var list = await client.GetFromJsonAsync<List<JobApplication>>(Applications);

        Assert.AreEqual(attack, list!.Single().Company);
    }

    [TestMethod]
    public async Task ExplainsWrongInput()
    {
        var id = await Create(Example);
        var wrong = Example with { Company = "  " };

        var created = await client.PostAsJsonAsync(Applications, wrong);
        var changed = await client.PutAsJsonAsync($"{Applications}/{id}", wrong);

        await AssertError(created, HttpStatusCode.BadRequest, "Enter a company.");
        await AssertError(changed, HttpStatusCode.BadRequest, "Enter a company.");
        Assert.AreEqual("Example Software", database.List().Single().Company);
    }

    [TestMethod]
    [DataRow("{ not json")]
    [DataRow("null")]
    [DataRow("""{ "company": null }""")]
    [DataRow("""{ "company": 5 }""")]
    [DataRow("""{ "day": "yesterday" }""")]
    public async Task ExplainsABodyThatCannotBeRead(string body)
    {
        var response = await client.PostAsync(Applications, new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertError(response, HttpStatusCode.BadRequest,
            "Send the application as JSON with text fields and the day as YYYY-MM-DD.");
    }

    [TestMethod]
    public async Task AnswersUnknownIdsWith404()
    {
        const string message = "This application does not exist. It may have been deleted.";

        await AssertError(await client.GetAsync($"{Applications}/99"), HttpStatusCode.NotFound, message);
        await AssertError(await client.PutAsJsonAsync($"{Applications}/99", Example), HttpStatusCode.NotFound, message);
        await AssertError(await client.DeleteAsync($"{Applications}/99"), HttpStatusCode.NotFound, message);
        await AssertError(
            await client.DeleteAsync($"{Applications}/99/history/last"), HttpStatusCode.NotFound, message);
    }

    [TestMethod]
    public async Task ExplainsAnIdThatIsTooLarge()
    {
        await AssertError(await client.GetAsync($"{Applications}/99999999999"), HttpStatusCode.NotFound,
            "The server cannot answer this request (status 404).");
    }

    [TestMethod]
    public async Task ServesThePageButNotInsideOtherWebsites()
    {
        var response = await client.GetAsync("/");

        Assert.Contains("<title>Application Tracker</title>", await response.Content.ReadAsStringAsync());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [TestMethod]
    [DataRow("other-website.example")]
    [DataRow("127.0.0.1")]
    [DataRow("localhost.other-website.example")]
    public async Task RejectsRequestsForAnotherHost(string host)
    {
        client.DefaultRequestHeaders.Host = host;

        var response = await client.GetAsync(Applications);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [TestMethod]
    [DataRow("text/plain")]
    [DataRow("application/x-www-form-urlencoded")]
    public async Task RejectsBodiesThatAreNotMarkedAsJson(string type)
    {
        // Browsers let any website send these two types without asking the server first.
        const string body = """{ "company": "Example", "position": "Apprentice", "status": "sent" }""";

        var response = await client.PostAsync(Applications, new StringContent(body, Encoding.UTF8, type));

        Assert.AreEqual(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.IsEmpty(database.List());
    }

    private async Task<int> Create(ApplicationInput input)
    {
        var response = await client.PostAsJsonAsync(Applications, input);
        response.EnsureSuccessStatusCode();
        var details = await response.Content.ReadFromJsonAsync<ApplicationDetails>();
        return details!.Application.Id;
    }

    private async Task<ApplicationDetails> Change(int id, ApplicationInput input)
    {
        var response = await client.PutAsJsonAsync($"{Applications}/{id}", input);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ApplicationDetails>())!;
    }

    private static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string message)
    {
        Assert.AreEqual(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.AreEqual(message, body!["error"]);
    }
}
