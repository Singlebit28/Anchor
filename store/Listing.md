# Microsoft Store listing, version 1.1.0

Texts to paste into Partner Center. The package is `release\Anchor-Store-1.1.0.msix`; how it is made: [docs/release.md](../docs/release.md).

## Short description
Sticky notes that stay where you put them. Type, draw or tick things off, and pin a note to the desktop or to one window. Free, offline, no account.

## Description
Anchor Notes keeps small notes where you need them: on the desktop, always on top, or attached to one window, so that the note moves and hides with it.

Type with bold, italic and underline. Turn a note into a checklist and back with one click. Or draw in it: choose Notepad to write by hand, or Both to type and draw in the same note. Circle a word, sketch a diagram under a paragraph, and go on typing below it.

Everything saves by itself and stays on your PC. There is no account, no advertising and no tracking, and the app has no network code.

Good to know: the notes file is not encrypted. Uninstalling the Store version deletes its notes, so make a backup first in Settings.

## What's new in this version
- Handwriting: draw with a finger, a pen or the mouse, over and below typed text. Choose it in each note under ⋯ → Input mode.
- Pen, pencil, highlighter, eraser, lasso, straight line, ruler, five kinds of paper, and zoom.
- One undo for text and ink. Export as a picture or PDF.
- Notes pinned to a Chrome or Edge window stay in front when you click inside that window.

## Product features
- Pin a note to the desktop, to one window, or always on top
- Type and draw in the same note
- Checklists: one click there and back
- Search in all notes, and a Trash
- Light and dark theme, seven colours, transparency
- Daily backup; export to text, Markdown, PNG and PDF
- Offline: no account, no tracking

## Search terms
sticky notes, notes, checklist, handwriting, desktop notes, pin note, to do

## Other fields
| Field | Value |
|---|---|
| Category | Productivity |
| Privacy policy | https://github.com/Singlebit28/Anchor/blob/main/PRIVACY.md |
| Support | https://github.com/Singlebit28/Anchor/issues |
| Additional licence terms | The text of `assets/Terms-of-Use.txt` |
| Collects personal information | No |
| System requirements | Windows 11, 64-bit. Touchscreen or pen: optional |

## Why runFullTrust is needed
Anchor Notes is a classic desktop (WPF) program. It places its notes among the windows of other programs with Win32 calls, which needs full trust. It does not ask for administrator rights.

## Notes for certification
No account is needed. After the start a note opens; the app stays in the notification area near the clock. To test handwriting: open a note, choose ⋯ → Input mode → Notepad, and draw with the mouse, a finger or a pen. To test pinning: press the pin button in a note and choose the desktop or a window. Start at sign-in is off until the user turns it on in Settings.

## Screenshots
PNG, at least 1366 x 768. Add one with real handwriting in a note.

## Before submitting
1. Draw with a real finger, and a pen if there is one: INK-1 to INK-12 in [docs/anchor-ink/testing.md](../docs/anchor-ink/testing.md).
2. Try it from the Store with the private audience first: MV-8 in [docs/testing.md](../docs/testing.md).
