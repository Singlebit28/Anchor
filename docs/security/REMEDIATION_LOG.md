# Remediation log

Every fix was written after a test had shown the problem, except B-09 (stand-in installer) and B-10, B-20 (no behaviour).

| Finding | Files | Change | Risk considered |
|---|---|---|---|
| B-01 | `NotesDatabase.cs`, `BackupService.cs`, `SettingsWindow.xaml.cs` | Restore compares the tables with Anchor's own; a file with triggers, views, virtual tables is refused at start too | The strict comparison is used only for restore, so it can never lock anybody out of their notes. A backup from a test version older than 1.0.0 with other tables would be refused |
| B-02 | `App.xaml.cs` | Daily backup also after saves | Runs in the background, one at a time, once a day, never during a restore, exit or sign-out. Copies cut off more than a day ago are removed |
| B-03 | `SqliteNoteStore.cs` | Unknown settings become defaults | Valid settings are read as before |
| B-04 | `BlockText.cs` | Any reader failure falls back to plain text | Formatting is lost only for broken content |
| B-05 | `App.xaml.cs` | Message instead of a crash | One new message, in the existing style |
| B-06 | `SqliteNoteStore.cs`, `App.xaml.cs` | Unreadable rows lead to the repair question | The file is moved aside, never deleted, and only if the user chooses |
| B-07 | `NotesDatabase.cs`, `SqliteNoteStore.cs` | `PRAGMA secure_delete = ON`; merge the `-wal` after a permanent deletion | Same file format; save time measured |
| B-08 | `SaveQueue.cs` | Failed deletion returns the edit to the queue | A newer edit still wins |
| B-09 | `installer/Anchor.iss` | Check ownership before removing | Copies installed with 1.0.1 keep the old uninstall record, so after an upgrade the sign-in entry is still removed in every case |
| B-10 | `.gitignore` | Ignore raw recordings | Nothing deleted |
| B-20 | `TaskTextBox.cs`, `ChecklistView.xaml.cs`, `BlockText.cs`, `NativeMethods.cs` | Remove 3 unused `using` lines, 2 unused constants | None |

No package was added, removed or updated. The storage format, shortcuts, look and pinning rules did not change.
