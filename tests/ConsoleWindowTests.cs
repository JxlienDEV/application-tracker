using System.Diagnostics;

namespace ApplicationTracker.Tests;

/// <summary>Starts the real program with a wrong option, so it stops before it opens a database or a browser.</summary>
[TestClass]
[OSCondition(OperatingSystems.Windows)]
public class ConsoleWindowTests
{
    private const string Question = "Press Enter to close this window.";

    [TestMethod]
    public void KeepsItsOwnWindowOpenAfterAnError()
    {
        // Without a window to share, the program gets its own, like after a double click.
        var errors = Run(Path.Combine(AppContext.BaseDirectory, "ApplicationTracker.exe"), "--wrong");

        Assert.Contains("Cannot use the option --wrong.", errors);
        Assert.Contains(Question, errors);
    }

    [TestMethod]
    public void DoesNotWaitInAWindowOfAnotherProgram()
    {
        var errors = Run("cmd.exe", @"/c .\ApplicationTracker.exe --wrong");

        Assert.Contains("Cannot use the option --wrong.", errors);
        Assert.DoesNotContain(Question, errors);
    }

    private static string Run(string file, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(file, arguments)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            CreateNoWindow = true, // The new window exists, but nobody sees it.
            RedirectStandardInput = true,
            RedirectStandardError = true,
        })!;
        process.StandardInput.WriteLine();
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(1, process.ExitCode);
        return errors;
    }
}
