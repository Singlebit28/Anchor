# Testing Anchor Ink

Result words as in [../testing.md](../testing.md). **Simulated** means: Windows made the touch, pen or mouse input (`InjectTouchInput`, a synthetic pen, `SendInput`), and it went the whole way through Windows and WPF into the real note window. No real finger, pen or hand was involved.

## Results (2026-12-31, Release build, Windows 11 build 26300, one display at 125%)

| Check | Result |
|---|---|
| Unit tests | Passed, 78 |
| Database and file tests | Passed, 49 |
| Window tests, all of them, with the whole-program tests run against the test build | Passed, 104 (96, and 8 with Chrome, Edge, VS Code and File Explorer in a run of their own); simulated input |
| of these: notes made by the real 1.0.4, upgraded by the test build, unchanged; safety copy still in the old format; 1.0.4 then refuses the file and leaves every byte as it was | Passed |
| of these: writing on a note attached to Chrome, Edge, VS Code, File Explorer: stays attached, in front of its window, in place | Passed; simulated input |
| The 124 checks of older features from the 1.0.2 audit, run again | Passed, all, as before; on the build just before the last three small fixes in [progress.md](progress.md) |
| Pictures of menus, tools, papers, checklists, small windows, settings, light and dark | Looked at: fine |
| PDF opened with Windows' own PDF reader | Passed: two A4 pages, break above the drawing, nothing cut |
| Setup of the test build over the installed 1.0.4 on this PC, with the real notes: closed Anchor by itself, 16 notes with the same content afterwards, safety backup made | Passed |
| Finished 1.0.4 files in `release\` | Unchanged (SHA-256) |
| Real finger, real pen, pressure by hand, palm, touch keyboard appearing | **Requires Manual Verification** |
| Scaling other than 125%, second monitor, high contrast by eye | **Requires Manual Verification** |
| Win+D, Explorer restart | **Untested**: not allowed without the user's approval |
| Sleep and resume | **Untested** |

Before any change, one window test failed in the first of two runs: see "Older than this feature" in [progress.md](progress.md).

## What the automatic tests cover

| Area | Where | Kind |
|---|---|---|
| Bounds with thickness and pressure, annotation or drawing, typing below, spaces after erasing and moving, anchors through edits, splits, joins, reordering and conversion, undo order, point format, hostile bytes, clipboard format, PDF structure | `Anchor.UnitTests/InkTests.cs` | Automated |
| Upgrade from schema 1, failed upgrade, saving only differences, stale saves, damaged strokes, backup, restore, duplicate, Trash, closed notes | `Anchor.IntegrationTests/InkDatabaseTests.cs` | Automated |
| Finger, pen with pressure and eraser end, resting hand, two fingers, interrupted touch, mouse tools, lasso, ruler, zoom, modes, menu, checklists, reflow, typing during a stroke, autosave, closing at once, restart, clipboard, PNG, PDF, Markdown, lock, desktop, always on top, attached window, looks, small windows, settings | `Anchor.Windows.Tests/InkTests.cs` | Automated, simulated input |
| Chrome, Edge, VS Code, File Explorer | `RealAppTests.Writing_on_a_note_attached_to_a_real_app` | Automated, simulated input; set `ANCHOR_REAL_APPS=1` |

Run them with `.\scripts\test.ps1`. The window tests move the mouse and touch the screen for about two minutes; keep your hands off. Pictures: set `ANCHOR_SHOTS` to a folder.

## Manual checklist: needs real hardware
Use the test build with its own data folder, so your notes are not touched: see [progress.md](progress.md). **Observed** is empty until a person has done it.

| # | Do | Expected | Observed |
|---|---|---|---|
| INK-1 | Notepad mode. Write a sentence with a finger, slowly, then fast | Every stroke appears under the finger at once, smooth, none missing or doubled, no dots | |
| INK-2 | Dots on i, short dashes, a small spiral | Dots and short marks are kept | |
| INK-3 | Two fingers: scroll up and down, 20 times, landing one finger a little before the other | The page follows. No mark is left | |
| INK-4 | Both mode: type, draw below, type again; circle a word, type again | First text goes below the drawing; after the circle it goes on where it was | |
| INK-5 | Both mode, **Text** tool: tap in the text | Caret there, touch keyboard comes. With the pen tool, drawing never brings it | |
| INK-6 | Pen: light and heavy strokes; turn it round and erase | Thin and thick lines; the other end erases | |
| INK-7 | Pen with the hand resting on the screen, a whole paragraph | No marks from the hand, the page does not move | |
| INK-8 | Write to the very edge, over the toolbar, over the title and the window border | Ink ends at the page. The note does not move or resize. No button is pressed | |
| INK-9 | Hold the pen at the bottom edge while drawing a long line | After a moment the page scrolls slowly and the line goes on | |
| INK-10 | Attach the note to Chrome, Edge, VS Code and File Explorer; write on it, click in the window, write again | The note stays in front of its window and attached | |
| INK-11 | Finger on a locked note; on a transparent and a frosted one; on a checklist | Ink, no movement. No box is ticked by drawing; the mouse ticks boxes | |
| INK-12 | 100, 125, 150, 175 and 200% scaling, and a second monitor with another scaling: draw, move the note over, draw again | Ink under the finger everywhere, sharp, in the same place on the text | |

Also open from before, and to be repeated with an inked note: MV-1 (Win+D), MV-2 (Explorer restart), MV-3 (second monitor), MV-5 (sleep), MV-6 (high contrast) in [../testing.md](../testing.md).
