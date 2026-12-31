# Anchor 1.1.0

**New: handwriting**
- Choose **⋯ → Input mode** in a note: **Note** (type, as before), **Notepad** (draw with a finger, a pen or the mouse) or **Both**.
- Pen, pencil, highlighter, eraser, lasso, straight line, ruler, five kinds of paper, zoom, and one undo for text and ink.
- Export as a picture (PNG) or PDF.
- The notes file gets a new format. Anchor makes a backup first. Older versions refuse the new file, so you cannot go back without that backup.

**Fixed**
- A note pinned to a Chrome or Edge window stays in front when you click inside that window. It used to drop behind it.

**Changed**
- The privacy text explains where the Microsoft Store version keeps its notes. Nothing changes for the versions here.

To update the portable version, exit Anchor and unzip this one over the old folder. Your notes stay.

Anchor is a small notes app for Windows 11 with checklists and pinning to the desktop or to one window. See `release/User-Guide.md` in the repository for what it does.

Anchor was called Stickly before. Notes, settings and backups come over by themselves; see `release/Installation-Guide.md`.

Anchor is free under the MIT License. The downloads also contain Microsoft files with their own conditions. By using a download you agree to the `Terms-of-Use.txt` in it.

**Download:** `Anchor-Portable-1.1.0.zip`. Unzip it and run `Anchor.exe`. The installer will follow once it has been tested on a clean PC.

## Known limits
- Not digitally signed, so Windows SmartScreen will probably warn on first start.
- The notes file is not encrypted.
- Windows of programs running as administrator cannot be chosen for pinning.
- A note pinned to a window must be given its window again after Anchor restarts.
- Handwriting was tested with simulated touch and pen input, not yet with a real finger or pen.
- Emoji are drawn in one colour.
- One open note uses about 96 MB of memory.
- Not yet checked by a person: the real Win+D, an Explorer restart, a second monitor, display scaling other than 125%, sleep and Windows restart, high contrast. Anchor is built for these, and stand-ins for the first two pass.
