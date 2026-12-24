using ApplicationTracker;
using Microsoft.Data.Sqlite;

var port = 5080;
var demo = false;
var path = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
    "application-tracker", "applications.db");

for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--demo") demo = true;
    else if (args[i] == "--database" && i + 1 < args.Length) path = args[++i];
    else if (args[i] == "--port" && i + 1 < args.Length
        && int.TryParse(args[i + 1], out port) && port is >= 1 and <= 65535) i++;
    else
    {
        // Stop here, because a mistyped option must not open the wrong database.
        Console.Error.WriteLine($"Cannot use the option {args[i]}. Options: --demo, --database <file>, --port <1 to 65535>");
        return 1;
    }
}

Database database;
try
{
    if (!demo)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    }
    database = new Database(demo ? "demo" : path, inMemory: demo);
}
// For example a folder, a file of another program or a place without write permission.
catch (Exception exception) when (
    exception is SqliteException or IOException or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine($"Cannot open the database {path}. {exception.Message}");
    return 1;
}
using var closeAtTheEnd = database;
if (demo) DemoData.Fill(database);
Console.WriteLine(demo ? "Database: in memory, changes are lost at the end" : $"Database: {path}");

var url = $"http://localhost:{port}";
await using var app = Server.Create(database, url);
try
{
    await app.StartAsync();
}
catch (IOException)
{
    Console.Error.WriteLine(
        $"Cannot use port {port}. Is the app already running? Use --port <number> for another one.");
    return 1;
}
Console.WriteLine($"Open {url} in the browser. Press Ctrl+C to stop.");
await app.WaitForShutdownAsync();
return 0;
