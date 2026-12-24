using ApplicationTracker;

var port = 5080;
var demo = false;
var path = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
    "application-tracker", "applications.db");

for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--demo") demo = true;
    else if (args[i] == "--database" && i + 1 < args.Length) path = args[++i];
    else if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[i + 1], out port)) i++;
    else
    {
        // Stop here, because a mistyped option must not open the wrong database.
        Console.Error.WriteLine($"Cannot use the option {args[i]}. Options: --demo, --database <file>, --port <number>");
        return 1;
    }
}

if (!demo)
{
    path = Path.GetFullPath(path);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
}
using var database = new Database(demo ? "demo" : path, inMemory: demo);
if (demo) DemoData.Fill(database);
Console.WriteLine(demo ? "Database: in memory, changes are lost at the end" : $"Database: {path}");

var url = $"http://localhost:{port}";
await using var app = Server.Create(database, url);
await app.StartAsync();
Console.WriteLine($"Open {url} in the browser. Press Ctrl+C to stop.");
await app.WaitForShutdownAsync();
return 0;
