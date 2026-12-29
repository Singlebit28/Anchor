# Anchor 1.0.2

Makes your notes safer, after a security check of the whole program. Updating is recommended for everyone. The look and the shortcuts did not change.

**Your notes**
- The daily backup is now also made when Anchor stays open for days.
- If a note in the file cannot be read, Anchor offers a backup instead of only showing an error.
- An unsaved edit is kept if deleting its note fails.
- Text you delete permanently is overwritten in the notes file. Backups can still contain it.

**Safety**
- A backup chosen in Settings is restored only if it is built like Anchor's own. Still, restore only backups you made yourself.
- Damaged settings can no longer stop notes from being saved.
- Pasting broken formatted text pastes the plain text instead of showing an error.

**Fixed**
- A note pinned to a window stays in front when you finish dragging that window.
- If Anchor is already running as administrator, a second start now says so.

To update the portable version, exit Anchor and unzip this one over the old folder. Your notes stay.

Anchor is a small notes app for Windows 11 with checklists and pinning to the desktop or to one window. See `release/User-Guide.md` in the repository for what it does.

Anchor was called Stickly before. Notes, settings and backups come over by themselves; see `release/Installation-Guide.md`.

Anchor is free under the MIT License. The downloads also contain Microsoft files with their own conditions. By using a download you agree to the `Terms-of-Use.txt` in it.

**Download:** `Anchor-Portable-1.0.2.zip`. Unzip it and run `Anchor.exe`. The installer will follow once it has been tested on a clean PC.

## Known limits
- Not digitally signed, so Windows SmartScreen will probably warn on first start.
- The notes file is not encrypted.
- Windows of programs running as administrator cannot be chosen for pinning.
- A note pinned to a window must be given its window again after Anchor restarts.
- Emoji are drawn in one colour.
- One open note uses about 96 MB of memory.
- Not yet checked by a person: the real Win+D, an Explorer restart, a second monitor, display scaling other than 125%, sleep and Windows restart, high contrast. Anchor is built for these, and stand-ins for the first two pass.
