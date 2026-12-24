namespace ApplicationTracker.Tests;

[TestClass]
public class RulesTests
{
    private static readonly ApplicationInput Valid =
        new(Company: "Example Software", Position: "Apprentice", Status: "sent");

    [TestMethod]
    public void AcceptsAnApplicationWithOnlyTheRequiredFields()
    {
        Assert.IsNull(Rules.FindError(Valid));
    }

    [TestMethod]
    public void RequiresCompanyAndPosition()
    {
        Assert.AreEqual("Enter a company.", Rules.FindError(Valid with { Company = "" }));
        Assert.AreEqual("Enter a position.", Rules.FindError(Valid with { Position = "" }));
    }

    [TestMethod]
    public void TrimsSpaces()
    {
        var trimmed = Rules.Trim(Valid with { Company = "   ", City = " Kassel " });

        Assert.AreEqual("Kassel", trimmed.City);
        Assert.AreEqual("Enter a company.", Rules.FindError(trimmed));
    }

    [TestMethod]
    public void LimitsTheLength()
    {
        Assert.IsNull(Rules.FindError(Valid with { Company = new string('a', 100) }));
        Assert.IsNotNull(Rules.FindError(Valid with { Company = new string('a', 101) }));
        Assert.IsNotNull(Rules.FindError(Valid with { Notes = new string('a', 5001) }));
    }

    [TestMethod]
    [DataRow("http://example.com")]
    [DataRow("https://example.com/jobs?id=1")]
    public void AcceptsWebLinks(string link)
    {
        Assert.IsNull(Rules.FindError(Valid with { Link = link }));
    }

    [TestMethod]
    [DataRow("javascript:alert(1)")]
    [DataRow("file:///C:/secret.txt")]
    [DataRow("example.com")]
    [DataRow("/jobs")]
    public void RejectsOtherLinks(string link)
    {
        Assert.AreEqual("The link must start with http:// or https://.", Rules.FindError(Valid with { Link = link }));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("Sent")]
    [DataRow("lost")]
    public void RejectsUnknownStatuses(string status)
    {
        Assert.AreEqual(
            "The status must be one of: planned, sent, interview, offer, rejected.",
            Rules.FindError(Valid with { Status = status }));
    }

    [TestMethod]
    public void RejectsDaysThatCannotBeRight()
    {
        Assert.IsNull(Rules.FindError(Valid with { Day = Rules.Today }));
        Assert.IsNotNull(Rules.FindError(Valid with { Day = Rules.Today.AddDays(1) }));
        Assert.IsNotNull(Rules.FindError(Valid with { Day = new DateOnly(26, 12, 1) }));
    }
}
