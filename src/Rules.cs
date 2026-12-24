namespace ApplicationTracker;

/// <summary>
/// What the page sends to create or change an application.
/// Missing text is empty. A missing day means today for a new status and no correction for the same status.
/// </summary>
public record ApplicationInput(
    string Company = "",
    string Position = "",
    string City = "",
    string Link = "",
    string Notes = "",
    string Status = "",
    DateOnly? Day = null);

public static class Rules
{
    public static readonly string[] Statuses = ["planned", "sent", "interview", "offer", "rejected"];

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public static ApplicationInput Trim(ApplicationInput input) => input with
    {
        Company = input.Company.Trim(),
        Position = input.Position.Trim(),
        City = input.City.Trim(),
        Link = input.Link.Trim(),
        Notes = input.Notes.Trim(),
    };

    /// <summary>Returns the first problem as a message for the user, or null if everything is fine.</summary>
    public static string? FindError(ApplicationInput input)
    {
        if (input.Company == "") return "Enter a company.";
        if (input.Position == "") return "Enter a position.";
        if (input.Company.Length > 100) return "The company can have up to 100 characters.";
        if (input.Position.Length > 100) return "The position can have up to 100 characters.";
        if (input.City.Length > 100) return "The city can have up to 100 characters.";
        if (input.Link.Length > 500) return "The link can have up to 500 characters.";
        if (input.Notes.Length > 5000) return "The notes can have up to 5000 characters.";
        if (input.Link != "" && !IsWebLink(input.Link)) return "The link must start with http:// or https://.";
        if (!Statuses.Contains(input.Status)) return $"The status must be one of: {string.Join(", ", Statuses)}.";
        if (input.Day > Today) return "The day cannot be in the future.";
        // Typing "26" as the year in a date field means the year 26, not 2026.
        if (input.Day?.Year < 2000) return "Enter the year of the day with four digits.";
        return null;
    }

    /// <summary>
    /// Keeps the history in order. A new status must not be older than the last entry.
    /// If the status stays the same, the day corrects the last entry and is compared with the one before it.
    /// </summary>
    public static string? FindOrderError(ApplicationInput input, List<StatusChange> history)
    {
        var earlier = input.Status == history[^1].Status ? history[..^1] : history;
        if (earlier.Count == 0 || (input.Day ?? Today) >= earlier[^1].Day) return null;
        return $"The day cannot be before the change on {earlier[^1].Day:yyyy-MM-dd}. If that day is wrong, correct it first.";
    }

    // The page shows the link to click on. A link like "javascript:..." would run code there.
    private static bool IsWebLink(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
