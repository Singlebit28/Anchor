# Anchor

Sticky notes for Windows 11 that stay where you put them. Write a note, turn it into a checklist, and pin it to the desktop or to one window. Free, offline, no account.

![Three Anchor notes: a checklist, the same list in a sand colour, and the dark theme](assets/screenshot.png)

## What you can do
- **Write.** Bold, italic, underline, find and undo. Everything saves by itself.
- **Tick things off.** One click turns a note into a checklist, and back, without losing anything.
- **Pin a note** to the desktop, to one window (it moves and hides with it), or always on top.
- **Find it again.** A list of all notes with search and a Trash.
- **Make it yours.** Light and dark themes, seven colours, transparency.
- **Keep it safe.** A backup every day, and export to text or Markdown.

**New in 1.1.0, not in the download here yet:** handwriting. Draw with a finger, a pen or the mouse, over and below typed text. See [docs/anchor-ink](docs/anchor-ink/overview.md).

## Get Anchor
You need Windows 11, 64-bit. Nothing else has to be installed, and you do not need administrator rights.

1. Open [Releases](../../releases) and download the newest `Anchor-Portable-….zip`.
2. Right-click the file and choose **Extract All**. Pick a normal folder such as Documents, not Program Files.
3. Open the new folder and run `Anchor.exe`.

Windows may say "Windows protected your PC", because Anchor is not digitally signed. If you downloaded it from this page, choose **More info**, then **Run anyway**. To check the file first, compare it with `SHA256SUMS.txt`: see the [installation guide](release/Installation-Guide.md).

Using the download means you agree to its [terms of use](assets/Terms-of-Use.txt). A normal installer will follow once it has been tested on a clean PC.

## First steps
| To | Do this |
|---|---|
| Make a new note from any program | Ctrl+Alt+N |
| Switch between text and checklist | The button at the bottom, or Ctrl+Shift+L |
| Pin the note | The pin button, or Ctrl+P |
| Change colour, size or transparency | The **⋯** button |
| See all notes, settings, or exit | Anchor's icon near the clock (press **^** if it is hidden) |

Closing a note never deletes it. The [user guide](release/User-Guide.md) has the rest.

## Your privacy
Anchor has no network code: no account, no tracking, no cloud. Your notes stay in a file on your PC. That file is not encrypted. Details: [PRIVACY.md](PRIVACY.md).

## Help
Found a fault or have an idea? Open an [issue](../../issues), without private note text. For security problems, see [SECURITY.md](SECURITY.md).

## Known limits
- **Not encrypted.** Anyone who can use your Windows account can read the notes. See [PRIVACY.md](PRIVACY.md).
- Windows of programs running as administrator cannot be chosen for pinning.
- A note attached to a window lets go when that window closes, or when Anchor restarts. Choose the window again from the note.
- Handwriting was tested with simulated touch and pen input, not yet with a real finger or pen.
- Emoji are drawn in one colour (a limit of WPF).
- Not yet checked by a person: the real Win+D, an Explorer restart, a second monitor, display scaling other than 125%, sleep and Windows restart, high contrast. Anchor is built for these, and stand-ins for the first two pass.
- One open note uses about 96 MB of memory, above the original 50 MB target. See the measurements in [docs/testing.md](docs/testing.md).

## Build it yourself
C#, .NET 10, WPF, SQLite. You need Windows, the .NET 10 SDK, and Inno Setup 6 for the installer. The commands are for Windows PowerShell:

```powershell
.\scripts\check-environment.ps1   # what is installed and what is missing
.\scripts\build.ps1               # build
.\scripts\test.ps1                # all automated tests; opens small windows for about a minute
.\scripts\package.ps1             # test, publish, installer and portable zip
```

To run a build without touching your own notes, give it another folder: `Anchor.exe --data-dir C:\Temp\anchor-test`.

If PowerShell refuses to run the scripts, start them with `powershell -ExecutionPolicy Bypass -File scripts\build.ps1`, which applies to that one command only.

| Read | For |
|---|---|
| [PRIVACY.md](PRIVACY.md) | What is stored, where, and what never happens |
| [SECURITY.md](SECURITY.md) | How to report a security problem |
| [docs/architecture.md](docs/architecture.md) | How the parts fit together |
| [docs/pinning.md](docs/pinning.md) | How pinning works, and what was tried first |
| [docs/database.md](docs/database.md) | Storage, saving, backup |
| [docs/decisions.md](docs/decisions.md) | Why it is built this way |
| [docs/testing.md](docs/testing.md) | What was tested, results and measurements |

## Licence
The source code is under the [MIT License](LICENSE). The downloads also contain parts by others, including seven Microsoft files with their own conditions: see the [terms of use](assets/Terms-of-Use.txt) and the [third-party licences](assets/Third-Party-Licences.txt).
