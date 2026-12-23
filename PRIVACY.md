# Privacy

Anchor has no account, no advertising, no analytics and no network code. It never sends your notes, or anything about you or how you use it, to anyone. It works without an internet connection.

This describes version 1.0.0.

## What is stored, and where

| What | Installed version | Portable version |
|---|---|---|
| Notes, settings, place and size of each note | `%LocalAppData%\Anchor\anchor.db` | `AnchorData\anchor.db` beside the program |
| Backups: one a day, the last seven kept, plus one before each restore or upgrade | `%LocalAppData%\Anchor\backups` | `AnchorData\backups` |
| Diagnostic log, at most about 1 MB | `%LocalAppData%\Anchor\logs` | `AnchorData\logs` |

- For a note's place, Anchor stores the Windows name of the display, such as `\\.\DISPLAY1`.
- For a note pinned to a window, it stores the program's file name, such as `chrome.exe`, to suggest that program next time. It does not store the window's title.
- The log holds start times, the number of notes, and the type and code location of errors. It never holds note text, titles or window titles, and it stays on your PC.
- If the notes file is damaged and you repair it, the damaged file stays beside it as `anchor.db.damaged-` and the date.

**If you used Stickly, the old name:** on its first start Anchor copies the old notes and backups. The originals stay in `%LocalAppData%\Stickly`, or in `SticklyData` beside the portable program. A note you later delete in Anchor is still in them.

Exports and manual backups go only where you choose to save them.

## Not encrypted
The notes file, backups and exports are not encrypted. Anyone who can use your Windows account, or read the disk, can read them. To protect them, encrypt the whole drive with a tool such as BitLocker or Windows device encryption.

## Other windows
To keep a note attached to a window, Anchor asks Windows where that window is and when it moves, is minimized, closes or comes to the front. It brings that window forward with the note when you ask for the note, and opens it again if it was minimized. When you open the list of windows to pin to, it reads the titles, program names and icons of your open windows to show them, and then forgets them. It does not read what is inside other windows, take screenshots or load code into other programs.

## Keyboard and clipboard
- The new-note shortcut (Ctrl+Alt+N, which you can change or turn off) is registered with Windows. Windows tells Anchor only when that combination is pressed. Anchor does not see what you type in other programs.
- Anchor reads the clipboard only when you paste into a note, and writes to it only when you copy or cut.

## Running in the background
Anchor keeps running behind its icon near the clock until you choose **Exit**; a setting makes it exit with the last note instead. It opens at sign-in only if you turn that on, which adds one entry for your Windows account that you can also see in Task Manager. There is no Windows service.

## Deleting your data
- **Move to Trash** keeps the note until you delete it permanently.
- **A permanently deleted note can still be found** in earlier backups, in a kept damaged file and in the old Stickly folder, and traces of its text can stay inside `anchor.db` until SQLite reuses that space.
- Uninstalling keeps your notes unless you answer **Yes** when asked. That deletes the whole `%LocalAppData%\Anchor` folder, and also `%LocalAppData%\Stickly` if Stickly's notes file is in it, but not exports or backups you saved elsewhere.
- For the portable version, delete its folder.

## What Windows itself may do
If Anchor crashes, Windows may record it and, depending on your Windows settings, send Microsoft an error report. The .NET runtime inside Anchor can add technical details to that report. Such a report can include parts of the program's memory. Anchor does not control this; you can under **Settings → Privacy & security → Diagnostics & feedback**.
