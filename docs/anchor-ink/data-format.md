# How ink is stored

Schema version 2 adds two tables to `anchor.db`. No existing table changed. Deleting a note deletes its rows through foreign keys.

## `NoteInput`: one row per note that is not a plain typed note
`Mode` (0 Note, 1 Notepad, 2 Both), `Paper` (0 blank, 1 ruled, 2 grid, 3 dotted, 4 ruled with margin), `Spacing` (units), `LineOpacity`. A note without a row is in Note mode on blank paper. So every note from before the upgrade is.

## `InkStrokes`: one row per stroke

| Column | Meaning |
|---|---|
| `NoteId`, `Id` | Key. A stroke with an ID never changes |
| `Position` | Depth, lowest at the back. Not whole numbers: a stroke can go between two others without touching them |
| `Kind` | 0 pen, 1 pencil, 2 highlighter |
| `Color` | `0xFFrrggbb`, or 0 for automatic (the colour of the text) |
| `Size` | Thickness, 0.5 to 60 units |
| `AnchorBlock`, `AnchorOffset`, `AnchorX`, `AnchorY` | What it holds on to: see [architecture](architecture.md). Offset −1 is a drawing below the line |
| `Room` | Free space kept below a drawing, 0 to 10 |
| `Points` | See below |

Units are WPF's, 1/96 inch at 100% scaling and 100% zoom. They do not depend on the display.

## `Points`
| Bytes | |
|---|---|
| 1 | Version, 1 |
| 1 | Flags: 1 = with pressure |
| variable | Number of points, 1 to 100,000 |
| per point | Change in x, change in y, in 1/64 unit, zigzag and variable length (as in Protocol Buffers); then one byte of pressure if there is any |

A typical written letter of 40 points takes about 165 bytes, and about 380 in the file with its row and index.

**Why not ISF**, WPF's own ink format? It is compact and proven, but it reads and writes through WPF's `StrokeCollection` on the UI thread, which `Core` and the background save cannot use, and damage to one blob would cost the whole drawing. Here damage costs one stroke at most, and saving one stroke writes one stroke.

## Reading is defensive
Lengths are checked against the bytes that are really there before anything is allocated. Numbers outside their limits, unknown versions, unknown kinds and left-over bytes make a stroke unreadable. No code or type name is ever read from the file: there is no `BinaryFormatter` and no XAML.

An unreadable stroke stays in the file untouched, the others are shown, and the note says that some handwriting could not be read. Saving never deletes a row it could not read. Damage that stops the file from opening leads to the usual repair (docs/database.md).

## Upgrade and older versions
Before the upgrade Anchor makes a safety backup in `backups`. The upgrade runs in one transaction: if it fails, the file is as it was. Anchor 1.0.x refuses a version 2 file with a message and leaves it untouched, so it cannot overwrite ink. To go back, use the safety backup.

## Clipboard
Copied ink has three forms: `Anchor.Ink.1` (the strokes, 20 MB at most, checked like the file), `PNG`, and an ordinary picture. Pasted strokes get new IDs. What they were attached to stays behind.
