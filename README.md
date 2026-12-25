# Application Tracker

[![Tests](https://github.com/JxlienDEV/application-tracker/actions/workflows/test.yml/badge.svg)](https://github.com/JxlienDEV/application-tracker/actions/workflows/test.yml)

A web app that runs on your own computer and keeps a list of your job applications. After a few weeks of applying it is easy to forget who has answered and how long the others have been silent. The board shows both, and the data stays in one file on your disk.

![Board with five columns: planned, sent, interview, offer and rejected. Each card shows a company, a position, a city and the days since the last status change.](docs/screenshot.png)

The companies in the picture are invented. They come from the demo option.

## Download

The finished program for 64-bit Windows is on the [releases page](https://github.com/JxlienDEV/application-tracker/releases/latest). Nothing has to be installed.

1. Download `application-tracker-win-x64.zip` and unpack the whole zip. The program needs the files next to it.
2. Double-click `ApplicationTracker.exe`. A console window opens, and the board opens in your browser.
3. To stop the program, close the console window.

Windows may show a warning because the program is not signed. GitHub Actions builds it from the code in this repository.

To look around with invented applications first, open a terminal in the unpacked folder and start `.\ApplicationTracker.exe --demo`. From a terminal, the browser does not open by itself. The other options are listed below.

## Start from the source code

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then:

```
git clone https://github.com/JxlienDEV/application-tracker.git
cd application-tracker
dotnet run --project src
```

The program prints the path of its database and the address to open, normally http://localhost:5080.

Options come after `--`, for example `dotnet run --project src -- --demo`.

| Option | Effect |
|---|---|
| `--demo` | Uses invented applications in memory. Your own data is not touched and changes are lost at the end. |
| `--database <file>` | Uses this database file. A relative path starts in the current folder. The default is `application-tracker/applications.db` in the local application data folder of your user. |
| `--port <number>` | Uses a different port than 5080, from 1 to 65535. |

## Using the board

Click a card, or select it with Tab and press Enter, to change the application, read its history or delete it. When you pick a new status you can also enter the day it happened, so applications from last month can be added with their real dates.

If you picked a wrong status, "Undo last change" in the dialog removes it from the history and goes back to the one before. A wrong day can be corrected in the same field as long as no newer status follows it.

The line above the board counts the applications per status. It also shows how many days passed on average between sending an application and the first answer. An interview, an offer and a rejection all count as an answer. If an application was sent more than once, the days count from the first time.

A second line names the companies that have not answered for 14 days or more, so I know where to ask again.

## API

| Request | Result |
|---|---|
| `GET /api/applications` | All applications, latest status change first |
| `GET /api/applications/{id}` | One application with its history |
| `POST /api/applications` | Creates an application, answers with 201 |
| `PUT /api/applications/{id}` | Replaces all fields of an application |
| `DELETE /api/applications/{id}/history/last` | Undoes the last status change and answers with the application |
| `DELETE /api/applications/{id}` | Deletes an application and its history, answers with 204 |
| `GET /api/statistics` | Number per status, average days until the first answer and companies without an answer for 14 days |

`POST` and `PUT` expect a body like this:

```json
{
  "company": "Example Software",
  "position": "Apprentice software developer",
  "city": "Kassel",
  "link": "https://example.com/jobs",
  "notes": "",
  "status": "sent",
  "day": "2026-03-02"
}
```

`company`, `position` and `status` are required. `status` is `planned`, `sent`, `interview`, `offer` or `rejected`. `day` is the day of the status change. Without it, the server uses today. If the status stays the same, `day` corrects the day of the last change and can be left out.

Wrong input gets status 400 and an unknown id gets 404, both with an `error` message. A body that is not marked as JSON gets 415.

## Database

SQLite with two tables:

- `applications`: id, company, position, city, link, notes, status, created
- `status_changes`: id, application_id, status, day

`application_id` is a foreign key. One application has one or more status changes, and deleting the application deletes them too. A new application or a new status is written to both tables in one transaction, so the board and the history cannot disagree.

The average in the statistics joins the history with itself, because the day of sending and the day of the answer are two rows of the same table:

```sql
SELECT AVG(days) FROM (
    SELECT julianday(MIN(answer.day)) - julianday(MIN(sent.day)) AS days
    FROM status_changes AS sent
    JOIN status_changes AS answer
      ON answer.application_id = sent.application_id AND answer.id > sent.id
    WHERE sent.status = 'sent' AND answer.status IN ('interview', 'offer', 'rejected')
    GROUP BY sent.application_id
)
```

## How it is built

The server is C# with ASP.NET Core. The page is plain HTML, CSS and JavaScript without a build step. The only package the app needs is [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite).

| File | Content |
|---|---|
| `src/Program.cs` | Reads the options and starts the server |
| `src/Server.cs` | The API and the protection against other websites |
| `src/Rules.cs` | Checks the input |
| `src/Database.cs` | All SQL |
| `src/DemoData.cs` | The invented applications |
| `src/ConsoleWindow.cs` | Finds out if the program was started by double click |
| `src/wwwroot/` | The page |
| `tests/` | Tests for the rules, the database, the API and the start by double click |
| `licenses/` | License of the SQLite package and a note about the .NET runtime, both for the download |

### The download

When I push a version tag, `.github/workflows/release.yml` runs the tests on Windows and builds the zip. Before it creates the release, it unpacks the zip in another folder, starts the program and requests the page.

.NET is packed into `ApplicationTracker.exe`, so the file has about 100 MB. I also tried a normal folder. It was not smaller and had about 350 files, which makes the program hard to find.

### Protection against other websites

The server only listens on your own computer, but any website open in your browser could try to send requests to it. Three things stop that:

- Only the host name `localhost` is accepted. A website that points its own domain at your computer gets status 400.
- Data must be sent as JSON. For JSON, `PUT` and `DELETE`, a browser first asks the server if another website may do this, and this server never agrees.
- Other websites cannot show the page inside a frame.

## Limits

- There are no accounts. Everyone who can use your computer account can read the data.
- The database file is not encrypted.
- Only the last history entry can be corrected or undone. To reach an older one, the newer ones have to be undone first and entered again.
- An application has one status at a time. A second interview can only be written into the notes.

## Tests

```
dotnet test
```

The API tests start the real server on a free port with an empty database in memory and send HTTP requests to it. The tests for the start by double click only run on Windows.

## License

[MIT](LICENSE)

That is the license of my code. The download also contains Microsoft.Data.Sqlite (MIT), SQLitePCLRaw (Apache 2.0), SQLite (public domain) and .NET. Most of .NET is MIT too, but the runtime inside the Windows program is under the [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm). Microsoft explains this in its [license information for Windows](https://github.com/dotnet/core/blob/main/license-information-windows.md).

The folder `licenses` in the download contains the other license texts and, for the runtime, a note with these two links.
