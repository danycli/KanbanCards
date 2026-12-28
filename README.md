<div align="center">

<img src="assets/readme/banner.webp" alt="Kanban Cards. Sticky notes that know their place. Five colored notes fanned out like a hand of cards." width="100%" />

<br/><br/>

<a href="https://github.com/danycli/KanbanCards/releases/latest/download/KanbanCardsSetup.exe"><img src="assets/readme/download.webp" alt="Download for Windows" width="280" /></a>

Free, open-source sticky notes for Windows that dock to the edge of your screen<br/>and double as a Kanban board. No account, and your notes stay on your PC.

[![Latest release](https://img.shields.io/github/v/release/danycli/KanbanCards?style=flat-square&label=release&color=4F46E5)](https://github.com/danycli/KanbanCards/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/danycli/KanbanCards/total?style=flat-square&color=A5D6A7)](https://github.com/danycli/KanbanCards/releases)
[![Tests](https://img.shields.io/github/actions/workflow/status/danycli/KanbanCards/tests.yml?branch=main&style=flat-square&label=tests)](https://github.com/danycli/KanbanCards/actions/workflows/tests.yml)
[![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-90CAF9?style=flat-square)](#install)
[![MIT license](https://img.shields.io/badge/license-MIT-CE93D8?style=flat-square)](LICENSE)

[Website](https://danycli.github.io/KanbanCards/) · [Install](#install) · [Shortcuts](#shortcuts) · [Your data](#your-data) · [Build it](#build-it-yourself)

</div>

<br/>

## Out of the way until you need it

Your cards rest as thin colored tabs on the edge of the screen. Move the mouse there and they slide out. Click one to edit it, or hit **New card** and start typing.

<img src="docs/img/demo.webp" alt="Demo: cards slide out from the screen edge and wobble while scrolling, a new note is written, and its card is moved from Inbox to Doing on the board." width="100%" />

A **red dot** marks overdue cards, even while the stack is closed. Scroll through a long stack and it wobbles. Dock it on the left or right and set how fast it moves, or turn the animations off. When you play a game or present, it hides on that screen.

<br/>

## A board for when things get serious

The same cards, in four lanes: **Inbox → Next → Doing → Done**. Drag them around, pin the important ones, and archive what you're finished with.

<img src="assets/readme/lanes.webp" alt="The board with colored cards in the Inbox, Next, Doing and Done lanes" width="100%" />

Search looks through titles, text, tags and checklist steps, with your words in any order. Filter by priority or due date to see only what matters today.

<br/>

## Everything on one note

Checklists with progress, tags, priorities, and due dates with a time. It saves as you type. A reminder stays until you answer it, holds back while something is full screen, and skips cards you've already finished.

<img src="assets/readme/note-and-reminder.webp" alt="Left: a yellow note with a checklist, tags, lane, priority and a reminder. Right: the date picker in the note's color, and a reminder with Snooze, Dismiss and Open." width="100%" />

<br/>

## Six colors, all the way through

Pick a color and the whole note follows: boxes, buttons, menus and calendar. Start blank, or from a template for meetings, daily plans and ideas.

<img src="assets/readme/colors.webp" alt="Six notes side by side in yellow, pink, blue, peach, green and lavender" width="100%" />

<br/>

## Glass, and a sound of its own

On Windows 11 your desktop shines through the board, the settings and the tray panel. Reminders play one of three sounds made for this app, and the tray icon opens a panel with everything one click away.

<img src="assets/readme/glass.webp" alt="The tray panel with quick actions, templates and switches, next to the settings and a reminder" width="100%" />

<br/>

## Install

1. [Download **KanbanCardsSetup.exe**](https://github.com/danycli/KanbanCards/releases/latest/download/KanbanCardsSetup.exe) (68 MB, with everything it needs included). It works on Windows 11, and on Windows 10 from version 1903.
2. Run it. It installs for your user only, so no administrator password is needed.
3. Press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>N</kbd> and write your first card.

> [!NOTE]
> The setup file isn't code-signed yet, so Windows SmartScreen may warn you. You can compare the file with the `SHA256SUMS` on the [release page](https://github.com/danycli/KanbanCards/releases/latest) before choosing **More info → Run anyway**.

Already have it? Open **Settings → Check for updates**.

<details>
<summary>Silent install and uninstall</summary>

<br/>

```powershell
# Install without any windows
.\KanbanCardsSetup.exe /SILENT /NORESTART

# Install somewhere else
.\KanbanCardsSetup.exe /DIR="D:\Tools\KanbanCards"
```

Uninstall from Windows **Settings → Apps**. It removes only the files setup installed, and keeps your cards unless you ask it not to.

</details>

## Shortcuts

| Keys | What happens |
| :--- | :--- |
| <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>N</kbd> | New card, from any app |
| <kbd>Ctrl</kbd> + <kbd>N</kbd> | New card, on the board |
| <kbd>Ctrl</kbd> + <kbd>F</kbd> | Search |
| <kbd>Enter</kbd> | Open the selected card |
| <kbd>Ctrl</kbd> + <kbd>↑</kbd> / <kbd>↓</kbd> | Move the selected card up or down |
| <kbd>Delete</kbd> | Delete the selected card (it asks first) |
| <kbd>Ctrl</kbd> + <kbd>Enter</kbd> | Save and close the note |
| <kbd>Esc</kbd> | Clear the search, or close the window |

The tray icon can also turn whatever text is on your clipboard into a card.

## Your data

- **It stays local.** Cards live in a SQLite database in `%LocalAppData%\KanbanCards`. The app only goes online to check GitHub for updates, and you can turn that off.
- **It's backed up.** A copy is made on each day your board changed, and the last seven are kept. Restore one from the board's **Data** menu.
- **It's yours.** Export everything as JSON or Markdown, and import JSON on another PC.

## Build it yourself

You need Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/danycli/KanbanCards.git
cd KanbanCards
dotnet run --project KanbanCards.csproj
```

```powershell
# Run the tests
dotnet test tests/KanbanCards.Tests

# Build the setup file into Installer\Output
.\Installer\build.ps1 -SelfContained
```

<details>
<summary>How it fits together</summary>

<br/>

C# and WPF on .NET 8, with Entity Framework Core and SQLite for storage and [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) for the tray.

```mermaid
flowchart LR
    Edge["Edge stack"] --> Notes
    Board --> Notes
    Editor["Note editor"] --> Notes
    Tray["Tray and hotkey"] --> Editor
    Notes["NoteService"] --> DB[("SQLite")]
    Reminders["ReminderService"] --> Notes
    Backups["DatabaseBackupService"] --> DB
    Fullscreen["FullScreenMonitorService"] -. hides .-> Edge
```

| Folder | What's inside |
| :--- | :--- |
| `Views`, `MainWindow.xaml` | The windows |
| `ViewModels` | What the windows show and do |
| `Services` | Saving, reminders, backups, updates, tray and hotkey |
| `src/KanbanCards.Setup` | The installer |
| `tests` | Tests, including ones that open the real windows off screen |

</details>

## Contributing

Found a bug or have an idea? [Open an issue](https://github.com/danycli/KanbanCards/issues/new/choose). Questions and screenshots of your setup go in [Discussions](https://github.com/danycli/KanbanCards/discussions). To change the code, start with [CONTRIBUTING.md](CONTRIBUTING.md).

<div align="center">
<br/>

**[MIT licensed](LICENSE)** · If it earned a spot on your screen edge, [give it a ⭐](https://github.com/danycli/KanbanCards)

</div>
