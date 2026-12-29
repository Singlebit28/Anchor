# Security audit, 2026-12-29

Second audit of Anchor: version 1.0.1 plus the changes after it. All source under `src/`, the installer, the scripts and the whole Git history were read. Nothing is claimed that was not seen in the code or shown by a test. What was not checked is listed at the end.

Findings B-01 to B-09 and B-11 are in the public version 1.0.1 and are fixed in 1.0.2. **If you use 1.0.1 or older, please update.** The regression tests in this repository show how some of them are triggered.

## Result
| Severity | Found | Fixed | Verified | Remaining |
|---|---|---|---|---|
| Critical | 0 | 0 | 0 | 0 |
| High | 0 | 0 | 0 | 0 |
| Medium | 2 | 2 | 2 | 0 |
| Low | 9 | 9 | 9 | 0 |
| Informational | 9 | 1 | 1 | 8, listed below |

No remote attack was found: Anchor has no network code. Every finding needs a prepared or damaged file, a program with other rights, or an unlucky moment.

## Findings
Line numbers are those of 1.0.1. Confidence is high for all: each was reproduced or is plain from the code. "Test" means an automated test that failed before the fix and passes after it.

### B-01 A restored backup could carry code that changes later notes
- **Medium**, data safety. `NotesDatabase.cs:119` `CheckHealth`. **FIXED AND VERIFIED**
- **Evidence and cause:** restore checked integrity, file mark and version, but not what kinds of objects the file contains. A SQLite trigger in it stayed active in the live notes file.
- **Impact:** text typed after the restore could be stored empty, without any message. **Needs:** the user restores a backup prepared by someone else.
- **Fix:** a restore from Settings accepts only a file whose tables are exactly the ones Anchor makes. The repair of a damaged file uses only Anchor's own backup folder and keeps a looser check, so that it can never refuse a good backup. At start, a notes file with triggers, views or virtual tables is refused.
- The first version of this fix looked only for triggers and the like. The independent review showed that a table with its own conflict rule does the same harm; the comparison was added for that.
- **Verified by:** tests `A_file_with_code_in_it_is_refused` and `A_backup_whose_tables_have_other_rules_is_refused`.

### B-02 "A backup every day" was made only at the start
- **Medium**, data loss. `App.xaml.cs:105` `OnStartup`. **FIXED AND VERIFIED**
- **Evidence and cause:** the only call was in the start-up code. Anchor is meant to stay open for days, with the PC sleeping in between.
- **Impact:** the newest automatic backup could be weeks old, although README and PRIVACY promise one a day. **Needs:** Anchor not restarted, and then a damaged file.
- **Fix:** also tried after each successful save; it does nothing if today's file exists. No timer was added.
- The first version of this fix could remove the oldest automatic backup while the user was restoring it. The independent review found this. No daily backup runs during a restore, exit or sign-out now.
- **Verified by:** tests `The_daily_backup_is_also_made_while_Anchor_stays_open` and `Restoring_a_backup_from_Settings_swaps_the_notes_and_restarts`, which failed 3 of 3 times before the correction.

### B-03 Impossible settings values were accepted
- **Low**, input validation. `SqliteNoteStore.cs:113` `LoadSettings`. **FIXED AND VERIFIED**
- **Cause:** only broken JSON was handled, not missing texts or unknown numbers.
- **Impact:** Anchor stops while starting, or every save fails (with the usual message) because the notes table refuses the value. **Needs:** damaged settings or a prepared backup.
- **Fix:** such values become the defaults. **Verified by:** test `Settings_with_impossible_values_fall_back`, three cases.

### B-04 Broken rich text on the clipboard caused an unhandled error
- **Low**, input validation. `BlockText.cs:150` `FromClipboard`. **FIXED AND VERIFIED**
- **Evidence and cause:** 22,056 random variations of rich text gave 236 errors of a kind the code did not expect, all from WPF's own reader. The slowest took 240 ms. No code was run and nothing was loaded from outside.
- **Impact:** the paste fails with "Something went wrong"; after four in 30 seconds Anchor closes, saving first. **Needs:** pasting broken content.
- **Fix:** any failure falls back to the plain text. **Verified by:** test `Broken_rich_text_is_pasted_as_plain_text`, two samples.

### B-05 No message if a copy with more rights holds the lock
- **Low**, reliability. `App.xaml.cs:59` and `:63`, `SingleInstance.cs:23`. **FIXED AND VERIFIED**
- **Impact:** if Anchor was started as administrator, a normal start stopped without a word. **Fix:** a message says what to do; the notes are not opened twice. The same holds for Stickly, the old program.
- **Verified by:** test `A_copy_that_Windows_keeps_apart_is_explained`, with a lock this account may not open. A real start as administrator is NOT VERIFIED.

### B-06 One unreadable value locked the user out
- **Low**, reliability. `SqliteNoteStore.cs:16` `LoadNotes`, `App.xaml.cs:78`. **FIXED AND VERIFIED**
- **Impact:** a sound file with, for example, one wrong date showed only an error message, although backups existed. Nothing was lost. **Fix:** it now leads to the usual repair question, and only backups whose notes can be read are offered.
- **Verified by:** tests `An_unreadable_row_is_reported_as_damage` and `Notes_that_cannot_be_read_offer_the_newest_readable_backup`.

### B-07 Text of permanently deleted notes stayed in the file
- **Low**, privacy. `NotesDatabase.cs:69` `Open`. Documented in PRIVACY.md before. **FIXED AND VERIFIED**
- **Fix:** SQLite now overwrites deleted text, and the write-ahead file is merged and emptied right after a permanent deletion. Save times did not change measurably. **Limits:** space freed by earlier versions (also copied into new backups), backups made before, and copies kept by Windows or the drive are not reached.
- **Verified by:** test `Permanently_deleted_text_is_wiped_from_the_file`.

### B-08 A failed permanent deletion dropped an unsaved edit
- **Low**, data loss. `SaveQueue.cs:69` `RunAsync`. **FIXED AND VERIFIED**
- **Impact:** if deleting failed (disk full, file locked) just after an edit, that edit was lost although the note stayed. **Fix:** the edit is queued again. **Verified by:** test `A_failed_deletion_keeps_the_unsaved_edit`.

### B-09 Uninstalling could remove things of another program
- **Low**, installer. `Anchor.iss:64` and `:118`. **FIXED AND VERIFIED**
- **Cause:** the sign-in entry named "Anchor" was removed whatever it started, and after a Yes the folder `%LocalAppData%\Anchor` was deleted without checking that the notes are in it. Task Manager's on/off record stayed behind.
- **Fix:** only an entry that starts this copy is removed, with its record; a folder is deleted only if it holds a notes file, a kept damaged file or a backup of Anchor.
- **Verified by:** the changed script with stand-in names, installed and uninstalled three times. The real setup is NOT VERIFIED on a clean account.

### B-10 A raw screen recording was about to enter the repository
- **Low**, repository. `marketing/`, not committed yet. **FIXED AND VERIFIED**
- An 85 MB unedited recording lies beside the finished video and was not ignored. It is now in `.gitignore`. It was not opened or deleted.

### B-11 A dragged window covered its note
- **Low**, function. `WinEventHook.cs`, `TargetTracker.cs`. Fixed by the maintainer before this audit, tested again here. **FIXED AND VERIFIED**
- Verified by `Notes_stay_in_front_when_a_drag_of_their_target_ends`.

## Informational
| ID | Subject | Status |
|---|---|---|
| B-12 | **Notes are not encrypted.** Windows data protection (DPAPI) would not stop other programs of the same user, which is the main threat, and would make notes and backups unreadable after a Windows reset or on another PC. Whole-drive encryption covers a stolen disk. Recommendation: leave it so, and keep saying so | REQUIRES USER DECISION if it is ever wanted |
| B-13 | **Not signed.** Windows warns, and nobody can prove who made a file | REQUIRES USER DECISION |
| B-14 | No NuGet lock files, see [DEPENDENCY_AUDIT.md](DEPENDENCY_AUDIT.md) | OPEN |
| B-15 | A note's window title is its title or first line; other programs and screen sharing can see it. Needed for Alt+Tab and screen readers. Now explained in PRIVACY.md | OPEN, by design |
| B-16 | A portable copy in a shared folder has that folder's rights: others could read its notes or replace its files | OPEN, by design |
| B-17 | An export is not written in one step, so a crash can leave half a file. The notes are not affected | OPEN |
| B-18 | A failed daily backup is only written to the log, not shown | OPEN |
| B-19 | The default shortcut Ctrl+Alt+N equals AltGr+N, which types a character on some keyboard layouts. It can be changed in Settings | OPEN |
| B-20 | Unused code: 3 `using` lines and 2 constants | FIXED AND VERIFIED |

## Suspicions that were wrong
| Suspicion | Status |
|---|---|
| A zero character cuts off stored text | FALSE POSITIVE: it is kept |
| The last save can lose a race against a crash | Not shown: 8 of 8 forced crashes kept the text |
| CA2100: SQL built from a variable | FALSE POSITIVE: constant text, values are parameters |
| Unused methods reported by analyzers | FALSE POSITIVE: used from XAML |

## Checked, nothing found
- **Secrets:** no keys, tokens, certificates, notes, databases or personal paths in any commit or tag. Commits use a GitHub noreply address.
- **Network and IPC:** no network API, listening port, pipe or socket. One named lock and one named event per data folder.
- **Monitoring:** no key, mouse, clipboard, screen or usage monitoring; no code injection; no reading of other programs' memory. Window titles are read only for the window list and never logged.
- **Window identity:** a target is its handle plus process and thread, checked before each use, so a reused handle ends the attachment. Titles are never used. Handles are never stored.
- **Overlays:** the least visible setting is 40%, so no note is invisible while it takes clicks. Notes do not cover the Windows sign-in or administrator prompt; that desktop is separate.
- **SQL, paths, commands:** parameters only; export names are cleaned; programs are started only to restart Anchor and to open its own data folder.
- **Log:** error type, code and place only.
- **Leftovers:** no TODO, FIXME, HACK, placeholder or test bypass.

## Independent review
A separate reviewer, which could only read, examined the changes. It found no critical or high problem, one medium fault introduced by the fix for B-02, the gap in the fix for B-01, and seven low points. All were corrected, and a second look at the corrections found only small points, which were settled too. Two corrections have no automated test: Stickly running as administrator, and releasing the files while the repair question is open. One point stays: an installation upgraded from 1.0.1 or older still removes the sign-in entry in every case when it is uninstalled.

## Not applicable
Electron, Tauri, Python, C or C++, Rust: not used. HTML injection, cross-site scripting: no HTML or web view. TLS, updater, servers: none. GitHub Actions: no workflows. Unsafe deserialization: only plain JSON into one fixed type.

## NOT VERIFIED
Real Win+D, Explorer restart, second monitor, other scaling, virtual desktops, sleep, lock, user switching, Remote Desktop, really elevated programs, full disk, runs of many hours, first install on a clean PC, Gitleaks, Semgrep, CodeQL, OSV-Scanner and Trivy.
