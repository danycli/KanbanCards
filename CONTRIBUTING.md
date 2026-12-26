# Contributing

Bug reports, ideas and pull requests are all welcome. You don't need to be an expert, and small fixes count.

## Report a bug or suggest something

[Open an issue](https://github.com/danycli/KanbanCards/issues/new/choose) and pick a form. For questions, or to show how you use the app, use [Discussions](https://github.com/danycli/KanbanCards/discussions).

## Change the code

You need Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/danycli/KanbanCards.git
cd KanbanCards
dotnet run --project KanbanCards.csproj
```

The app uses your real cards in `%LocalAppData%\KanbanCards`. To work on a separate set, point it at another folder first:

```powershell
$env:KANBANCARDS_DATA_DIR = "$env:TEMP\KanbanCardsDev"
```

If the installed app is already running, quit it from the tray first. Only one copy can run at a time.

## Before you open a pull request

1. Run `dotnet test tests/KanbanCards.Tests`.
2. Add a test if you fixed a bug or changed how something behaves.
3. Add a screenshot if you changed something people can see.
4. Keep each pull request to one topic. For anything large, open an issue first so nobody's work goes to waste.

"How it fits together" in the [README](README.md#build-it-yourself) shows where things live.
