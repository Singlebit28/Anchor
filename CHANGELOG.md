# Changelog

## 1.1.0 (not published)
- **Handwriting.** Each note has an input mode in the **⋯** menu: **Note** (type, as before), **Notepad** (draw with a finger, a pen or the mouse) or **Both** (type and draw in the same note). Changing it never loses anything.
- In **Both**, typing after a drawing goes on below it by itself. Marks on text, such as circles and underlines, move nothing and stay with their words.
- Pen, pencil, highlighter, eraser, lasso, straight line, ruler, colours and sizes, five kinds of paper, zoom. One undo history for text and ink.
- Export as a picture (PNG) or PDF. Markdown export saves handwriting as a picture beside the file; plain text says that it cannot hold it.
- Settings → **Handwriting**.
- The notes file gets a new format. Anchor makes a backup first. Older versions refuse the new file instead of damaging it.

## 1.0.4 (not published)
- A note pinned to a Chrome or Edge window stays in front when you click inside that window. It used to drop behind it.

## 1.0.3 (not published)
- Prepared for the Microsoft Store as "Anchor Notes": start at sign-in uses Windows' startup task there, and notes are kept in the Store version's own folder. Its first start copies the notes of an installed Anchor, or of Stickly, and leaves the originals.
- The privacy text and Settings say that uninstalling the Store version deletes its notes, and to back up first.

## 1.0.2 (2026-12-29)
- A note pinned to a window stays in front of it when you finish dragging that window. It used to drop behind.
- The daily backup is also made while Anchor stays open for days. It used to be made only at the start.
- A backup chosen in Settings is restored only if its tables are exactly the ones Anchor makes. A prepared file could silently empty notes that were saved later.
- A notes file with a value that cannot be read now leads to the usual repair with a backup, instead of only an error message.
- Permanently deleted text is overwritten in the notes file.
- Damaged settings can no longer stop notes from being saved.
- Pasting broken rich text falls back to its plain text instead of showing an error.
- If a copy of Anchor started as administrator is using the notes, a second start says so instead of failing silently.
- An unsaved edit is kept if deleting its note fails.
- Uninstalling removes the sign-in entry only if it belongs to the installed copy (from the next new installation on; an upgraded copy still removes it always), and offers to delete a data folder only if Anchor's notes are in it.

## 1.0.1 (2026-12-24)
- Checklists: checkboxes follow the text size, line up with the first line of the task and sit close to it, and rows are compact again.

## 1.0.0 (2026-12-23, release candidate)
First version. Called Stickly until 2026-12-23, now Anchor; notes, settings and backups from Stickly come over at the first start.

- Notes with basic formatting, find, undo and redo, automatic saving.
- Checklists with reordering, progress, hiding and clearing completed tasks. Switching modes keeps text, order, formatting, blank lines and completion.
- Pinning to the desktop or to one application window, always on top, position lock.
- Notes list with search, Trash and recovery.
- Light, dark and high-contrast themes; note colours, transparency, frosted glass, compact mode.
- Tray icon, start at sign-in, global new-note shortcut, single instance, session restore.
- Daily backups, manual backup and restore, recovery from a damaged file, export to text and Markdown.
- Per-user installer and portable version.
- MIT License for the source code. Setup shows terms of use, which also cover the Microsoft files in the downloads.
- Restoring a backup that turns out to be unreadable puts the notes from before back.
- Setup and uninstall leave another program that is also called Stickly alone.
- Release files no longer contain the folder and user name of the PC they were built on.
- Notes you ask for come into view: when pinning to a covered or minimized window, with **Bring to front**, **Show open notes**, the tray icon, a second start, and for new notes that start on the desktop.
- A ticked pin mode can be turned off by choosing it again. "Saved." goes away by itself. A long title can be used to move the note. Long checklists scroll while a task is dragged. Esc closes Settings and the notes list.
- Performance (2026-12-23): closed checklists no longer stay in memory; about half the CPU time while warming up; less work on each app switch with a note pinned to the desktop.
