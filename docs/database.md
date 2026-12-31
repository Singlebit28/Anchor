# Database

SQLite, one file: `%LocalAppData%\Anchor\anchor.db`. The portable version uses `AnchorData\` beside the program, the Microsoft Store version `%LocalAppData%\Packages\SingleBit.AnchorNotes_…\LocalState\` (decision D16).

```mermaid
erDiagram
    Notes ||--o{ Blocks : "lines, in order"
    Notes ||--o{ WindowStates : "one place per pin mode"
    Notes ||--o| PinningStates : ""
    Notes ||--o| NotePreferences : ""
    Notes ||--o| NoteInput : "input mode, paper"
    Notes ||--o{ InkStrokes : "handwriting"
    AppSettings { text Key text Value }
```

| Table | Holds |
|---|---|
| `Notes` | ID, title, kind (text or checklist), created, modified, deleted, open or closed |
| `Blocks` | Every line of every note: stable ID, position, text, formatting, done, spacer |
| `WindowStates` | Position and size for each pin mode, relative to a monitor |
| `PinningStates` | Mode, lock, offset from the target, target program's file name |
| `NotePreferences` | Colour, text size, transparency, compact, frosted |
| `NoteInput` | Input mode and paper. Plain typed notes have no row (since schema 2) |
| `InkStrokes` | Every handwritten stroke: look, place, and what it holds on to (since schema 2) |
| `AppSettings` | Preferences as key and value |

`Blocks` is the only place that holds note text. Both modes show the same rows, so there is never a second copy to disagree with. Deleting a note removes its rows in the other tables through foreign keys.

Formatting is stored as `start,length,style` triples rather than markup. Bad values are ignored on load; the text itself is always kept.

## Transactions
A **transaction** is a group of changes that happens completely or not at all. Every save is one. If the PC loses power halfway, SQLite rolls back to the last complete save. The file uses write-ahead logging (`-wal` beside the database): changes go to the log first and are merged later, which keeps saving quick and safe.

## Schema versions
`PRAGMA user_version` holds the version. `NotesDatabase.Migrations` lists the upgrades in order; each runs in a transaction, after an automatic safety backup. A file from a *newer* Anchor is refused and left untouched. `PRAGMA application_id` marks the file as Anchor's, so an unrelated database cannot be restored by accident. A backup chosen in Settings is restored only if its tables are exactly the ones Anchor makes, and a notes file with triggers, views or virtual tables is refused: such rules could silently change what is saved.

| Schema | Since | Change |
|---|---|---|
| 1 | 1.0.0 | First |
| 2 | 1.1.0 | `NoteInput` and `InkStrokes` added, nothing else changed. Format: [anchor-ink/data-format.md](anchor-ink/data-format.md) |

## Notes from Stickly
Anchor was called Stickly until 2026-12-23. When `anchor.db` does not exist and `stickly.db` does, the first start brings the notes over (`LegacyData`, called from `App.BringOldNotes`):

1. It takes Stickly's instance lock. If Stickly is running, Anchor says so and closes without creating anything.
2. It copies the old backups, giving them the new extension.
3. It copies `stickly.db` and its `-wal`, and makes a checked safety backup (`before-anchor-<time>.anchorbackup`) from that copy.
4. Only then does the copy get the name `anchor.db`. An interrupted run starts again.

The old files are only read, never changed or deleted. An existing `anchor.db` is never overwritten or merged. The old places are `%LocalAppData%\Stickly`, `SticklyData\` beside a portable program, and the `--data-dir` folder itself. Damaged or newer data is copied as it is, so the normal messages below handle it. If `anchor.db` is deleted by hand while `stickly.db` still exists, the old notes are copied again.

The Store version does the same at its first start with `%LocalAppData%\Anchor\anchor.db`, or with Stickly's notes if there is no installed Anchor.

The name change did not touch the schema or `application_id`, and Settings can restore `.sticklybackup` files.

## Backup and restore
- Backups use SQLite's online backup, never a plain file copy, because the newest changes may still be in the `-wal` file. Each backup is checked before it gets its final name.
- One automatic backup a day, at the start or after the first save of a new day, last seven kept. Manual and safety backups are never removed.
- No daily backup runs during a restore or while Anchor stops. Copies left by a backup that was cut off are removed after a day.
- Restore checks the file, backs up the current notes, copies the backup in, then restarts Anchor. If the restored notes cannot be read, the notes from before are put back.

## A damaged file
It is detected on start by an integrity check and by reading every note. Anchor offers the newest backup that it can read, and asks before doing anything. The damaged file is renamed (`anchor.db.damaged-<time>`), never deleted.

## Not encrypted
The file is protected only by your Windows account. Anyone who can open that account, or read the disk, can read the notes. Deleted text is overwritten in the file (`PRAGMA secure_delete`), which costs no measurable time. That does not reach backups, space freed by versions up to 1.0.1, or copies kept by Windows or the drive.

Encryption was considered and left out: see [security/SECURITY_AUDIT.md](security/SECURITY_AUDIT.md), B-12.
