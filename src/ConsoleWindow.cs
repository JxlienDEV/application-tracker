using System.Runtime.InteropServices;

namespace ApplicationTracker;

public static class ConsoleWindow
{
    /// <summary>
    /// True after a double click, because Windows then opens a window only for this program.
    /// In a terminal, the shell or "dotnet run" uses the same window, so there are at least two programs.
    /// </summary>
    public static bool IsOnlyForThisProgram() =>
        OperatingSystem.IsWindows() && GetConsoleProcessList(new uint[1], 1) == 1;

    // Returns the number of programs in the window, even if the list is too short for all of them.
    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList(uint[] list, uint length);
}
