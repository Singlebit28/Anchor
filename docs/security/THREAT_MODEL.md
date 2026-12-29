# Threat model

Anchor is one program for one Windows user. It has no server, account, network code, service or driver, and it never asks for administrator rights.

## What is worth protecting
| Asset | Where |
|---|---|
| Note text, titles and settings | `anchor.db` and its `-wal`, in the user's own data folder |
| Backups and exports | `backups\`, and wherever the user saves them |
| The user's other windows and what they type | Anchor must not read, cover or disturb them more than pinning needs |

## Trust boundaries
| What comes in | Trusted? | What guards it |
|---|---|---|
| Files chosen for restore | No | Integrity check, file mark, version, exactly Anchor's own tables, safety backup first, undone if the notes cannot be read |
| `anchor.db` at start | No | Integrity check, file mark, version, no triggers or views. A damaged file is kept and never replaced without asking |
| Clipboard, only on paste | No | Reduced to characters, bold, italic and underline. Pictures, links, fonts and objects are dropped. Falls back to plain text |
| Titles, names and icons of other windows | No | Shown as plain text in the window list, then forgotten. Never used to recognise a window |
| Command line | The same user | Only `--data-dir` and `--startup` are read |
| A second start of Anchor | The same user and session | A named event without any content. It can only show the notes or make an empty one |
| Window messages from other programs | The same user | Tray, shortcut and display messages only. None carries text or a path |

Operations with reach beyond Anchor: one `Run` entry, or in the Store version a startup task, for start at sign-in (only if turned on), moving and ordering the user's windows through public Windows calls, and opening the data folder in Explorer.

## Threats
| Threat | Answer | What remains |
|---|---|---|
| Harmful clipboard content | See above. Text is stored through SQL parameters and is never run | A fault inside WPF's own rich text reader |
| Malformed note content | Values are limited when read. A note that cannot be read leads to the repair question | |
| Damaged settings | Unknown or missing values become the defaults | |
| Crafted backup | Refused, or undone | A valid backup can still contain unwanted notes |
| Another Windows account | The data folder in the user profile is private to the account | A portable copy has the rights of the folder it is put in |
| A harmful program in the same account | Not defended. Windows gives it the same rights as Anchor | It can read the notes file, like any other file of the user |
| Compromised dependency | Two direct packages, exact versions, from nuget.org | No lock files, no independent scanner run |
| Note attached to the wrong window | Tied to the window handle together with its process; the attachment ends when the window closes or Anchor stops; handles are never stored | |
| Exposure on screen | Notes are ordinary windows, so screenshots and screen sharing show them. A note's window title is its title or first line, which other programs can read | The user decides what to show |
| Unauthorised system access | No hooks inside other programs, no key or mouse monitoring, no memory access. Windows of elevated programs are not offered | |
| Unsafe updates | There is no updater. Downloads can be compared with `SHA256SUMS.txt` | Files are not signed, so a changed file and a changed list from the same place would not be noticed |
| Data loss | Every save is one transaction, daily backup, safety backup before a restore or upgrade | A lost disk takes the backups beside the notes with it |

## Outside the scope
Protection from an administrator, from malware running as the user, and from someone holding an unencrypted disk.
