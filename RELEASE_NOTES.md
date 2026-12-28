# KanbanCards v1.6.0 — Glass, motion and sound

## New

- Things move now. Cards wobble when you scroll, pop up when added, fly to their new lane and drop out when deleted. Notes swing while you drag them, and every window opens, closes, minimizes and maximizes with an animation. One switch in Settings turns it all off.
- A frosted glass look: on Windows 11 your desktop shows through the board, the settings and the tray panel.
- A new logo.
- A new panel for the tray icon, with your open and overdue cards, quick actions, templates and switches. One click on the icon opens the board.
- Reminders play a sound made for this app. Choose from three in Settings, or turn it off.
- The board can be maximized, and snaps to the screen edges like any other window.

## Updated

- Adding a due date now turns its reminder on. You can switch it off right there.
- Export files carry the date in their name, and large boards can be imported.

## Fixed

- Reminders appear on the minute they are due instead of up to 30 seconds later.
- Importing no longer skips the second of two cards with the same content.
- A damaged import file is explained in plain words, and your cards stay untouched.
- Dates in a Markdown export are the same in every Windows language.

# KanbanCards v1.5.2 — A much smaller download

## Updated

- The download is 67 MB instead of 227 MB. Setup now uses the .NET Framework that Windows already includes, and leaves out languages the app doesn't use.
- An installed app takes about 154 MB instead of about 400 MB, because the uninstaller is no longer a second copy of everything.

## Fixed

- "Start with Windows" now works on new Windows accounts, where it was silently skipped before.

# KanbanCards v1.5.1 — Notes in their own color

## Updated

- Redesigned the note window: the white panels and boxes are gone, and every control, dropdown and the date picker now use a shade of the note's own color.
- Lane, priority and due date share one size and shape, with a colored dot for the lane and a flag for the priority.
- The lane boxes on board cards match the color of their card.

## Fixed

- Everything in a note lines up on the same left and right edge, including the color dots, checklist, tags and buttons.
- The scroll bar in a note no longer pushes the text sideways when it appears.
- The calendar no longer shows a white frame around the days.

# KanbanCards v1.5.0 — A new look, and nothing gets lost

## Updated

- Redesigned the note editor: the text, checklist and tags scroll together, tags are chips, the checklist shows its progress, and lane, priority and due date sit in one panel. A due date now has a time.
- Redesigned the board: cards carry their note color, lanes fill the window, overdue cards stand out, and a line shows where a dragged card will land.
- Edge stack cards show lane, due time and checklist progress, and mark overdue cards even while the stack is closed.
- Search also covers tags and checklist steps, and matches several words in any order.
- Redesigned settings, reminders, prompts and notices in the same style. Every button has a name for screen readers.
- A backup is made automatically on each day the board changed; the last seven are kept.

## Fixed

- Closing a new card no longer throws away its text without asking.
- Text typed just before quitting or signing out of Windows is saved.
- An open editor can no longer overwrite a lane, pin or reminder changed elsewhere, or bring back a deleted card.
- A reminder stays until it is answered, waits while an app is full screen, and is not shown for finished cards.
- Finished cards no longer count as overdue.
- Moving a card stores its lane and position in one step.
- Settings changed in two places no longer overwrite each other, and moving a slider no longer writes the file on every step.
- Restoring a backup closes open editors first, so old text cannot be saved into the restored board.
- An update without a checksum or a matching signature is refused.
- Uninstalling removes only the files setup installed, not everything in the chosen folder.

# KanbanCards v1.4.0 — Calm Kanban & Planning Tools

## Added

- Added Inbox, Next, Doing, and Done workflow lanes with search, card moving, pinning, and lane reordering.
- Added archive and restore, priorities, and due-date filters for organizing cards.
- Added local due-date reminders with snoozing, dismissal, and a Settings toggle.
- Added editable checklist rows, lightweight tags, and meeting, daily-plan, and idea templates.
- Added JSON and Markdown export, JSON import preview with duplicate skipping, and SQLite backup restore.
- Added global Ctrl+Alt+N quick capture and tray-based clipboard capture.
- Added adjustable editor text size, clearer focus/accessibility states, and compact board cards.

## Updated

- Updated the note editor with a read-only, note-colored date picker and clearer calendar selection states.
- Updated tag and checklist fields with consistent insets, stronger contrast, and sticky-note-matched surfaces.
- Updated lane selectors and task-completion notifications to match the rounded card styling.
- Made the Windows installer and app self-contained so users do not need to install the .NET Desktop Runtime separately.
- Preserved existing note text and colors with additive database migrations and automatic pre-migration backups.
- Improved in-app upgrades to preserve the existing install path, startup entry, and shortcut choices.
