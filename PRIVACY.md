# Privacy

Anchor has no account, no advertising, no analytics and no network code. It never sends your notes, or anything about you or how you use it, to anyone. It works without an internet connection. Handwriting is treated exactly like typed text: it stays in the notes file, is never sent anywhere, and is not turned into text.

This describes version 1.1.0. Versions up to 1.0.4 have no handwriting; the rest applies to them too. In 1.0.1 and older, the daily backup is made only when Anchor starts, deleted text is not overwritten, and uninstalling with **Yes** deletes `%LocalAppData%\Anchor` without checking what is in it.

## What is stored, and where

| What | Version from the setup file | Portable version |
|---|---|---|
| Notes with their handwriting, settings, place and size of each note | `%LocalAppData%\Anchor\anchor.db` | `AnchorData\anchor.db` beside the program |
| Backups: one a day, the last seven kept, plus one before each restore or upgrade | `%LocalAppData%\Anchor\backups` | `AnchorData\backups` |
| Diagnostic log, at most about 1 MB | `%LocalAppData%\Anchor\logs` | `AnchorData\logs` |

The **Microsoft Store version** keeps the same files in its own folder, `%LocalAppData%\Packages\SingleBit.AnchorNotes_…\LocalState`. **Windows deletes that folder, with all notes and automatic backups, when you uninstall Anchor**: see [Deleting your data](#deleting-your-data). Settings → Data shows the exact place.

- For a note's place, Anchor stores the Windows name of the display, such as `\\.\DISPLAY1`.
- For a note pinned to a window, it stores the program's file name, such as `chrome.exe`, to suggest that program next time. It does not store the window's title.
- The log holds start times, the number of notes, and the type and code location of errors. It never holds note text, handwriting, titles or window titles, and it stays on your PC.
- If the notes file is damaged and you repair it, the damaged file stays beside it as `anchor.db.damaged-` and the date.

**If you used Stickly, the old name:** on its first start Anchor copies the old notes and backups. The originals stay in `%LocalAppData%\Stickly`, or in `SticklyData` beside the portable program. A note you later delete in Anchor is still in them.

**If you change to the Store version** from an Anchor installed with the setup file, its first start copies your notes and backups. The originals stay in `%LocalAppData%\Anchor`. From then on the two versions have separate notes, and a note you later delete in one can still be in the other.

Exports and manual backups go only where you choose to save them.

## Not encrypted
The notes file, backups and exports are not encrypted. Anyone who can use your Windows account, or read the disk, can read them. To protect them, encrypt the whole drive with a tool such as BitLocker or Windows device encryption.

## Other windows
To keep a note attached to a window, Anchor asks Windows where that window is and when it moves, is minimized, closes or comes to the front. It brings that window forward with the note when you ask for the note, and opens it again if it was minimized. When you open the list of windows to pin to, it reads the titles, program names and icons of your open windows to show them, and then forgets them. It does not read what is inside other windows, take screenshots or load code into other programs.

Notes are ordinary windows. Screenshots, screen recordings and screen sharing show them, and other programs under your account can read a note's window title, which is the note's title or its first line. Hide or close notes before you share your screen.

## Keyboard and clipboard
- The new-note shortcut (Ctrl+Alt+N, which you can change or turn off) is registered with Windows. Windows tells Anchor only when that combination is pressed. Anchor does not see what you type in other programs.
- Anchor reads the clipboard only when you paste into a note, and writes to it only when you copy or cut. To know whether **Paste** can be offered for handwriting, it asks Windows whether handwriting is on the clipboard, without reading it.
- Touch, pen and mouse are seen only inside Anchor's own windows. The camera is never used.

## Running in the background
Anchor keeps running behind its icon near the clock until you choose **Exit**; a setting makes it exit with the last note instead. It opens at sign-in only if you turn that on, which adds one entry for your Windows account that you can also see in Task Manager. The Store version is always listed there, turned off until you turn it on. There is no Windows service.

## Deleting your data
- **Move to Trash** keeps the note until you delete it permanently.
- **A permanently deleted note can still be found** in backups, in a kept damaged file and in the old Stickly folder. Inside `anchor.db` its text is overwritten when it is deleted, but Windows and the drive may keep older copies of the file's contents, so do not count on it being unrecoverable. Version 1.0.1 and older did not overwrite it: what they deleted can stay in the file, and in backups made from it, until SQLite reuses that space.
- **Uninstalling the Microsoft Store version deletes its notes, settings and automatic backups. Windows does not offer to keep them.** So does **Reset** in Windows Settings. To keep your notes, first choose **Settings → Data → Back up now** in Anchor and save the backup in another folder, such as Documents. A backup can be restored into Anchor; an export to text or Markdown can only be read. Older notes in `%LocalAppData%\Anchor` or `%LocalAppData%\Stickly` are not deleted.
- Uninstalling the version from the setup file keeps your notes unless you answer **Yes** when asked. That deletes the whole `%LocalAppData%\Anchor` folder if Anchor's notes or backups are in it, and also `%LocalAppData%\Stickly` if Stickly's notes file is in it, but not exports or backups you saved elsewhere.
- For the portable version, delete its folder.

## What Windows itself may do
If Anchor crashes, Windows may record it and, depending on your Windows settings, send Microsoft an error report. The .NET runtime inside Anchor can add technical details to that report. Such a report can include parts of the program's memory. Anchor does not control this; you can under **Settings → Privacy & security → Diagnostics & feedback**. For the Store version, Microsoft also shows the publisher of Anchor totals such as the number of installations, and crash reports.
