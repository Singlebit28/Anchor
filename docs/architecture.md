# Architecture

## Layers

```mermaid
flowchart TD
    App["Anchor.App<br/>WPF windows, view models, themes"] --> Win["Anchor.Windows<br/>Win32: pinning, tray, hotkey, displays"]
    App --> Inf["Anchor.Infrastructure<br/>SQLite, backup, log, paths"]
    App --> Core
    Win --> Core["Anchor.Core<br/>notes, documents, rules"]
    Inf --> Core
```

`Core` is plain C#: no WPF, no Win32, no SQLite. That is why the rules that matter most (conversion, undo, save order, placement, pin transitions) can be tested in milliseconds without a screen.

| Project | Main types |
|---|---|
| Core | `Note`, `NoteDocument`, `InkDocument`, `InkCodec`, `DocumentBlock`, `UndoHistory`, `SaveQueue`, `Placement`, `PinStateMachine`, `AttachmentStack` |
| Infrastructure | `NotesDatabase`, `SqliteNoteStore`, `BackupService`, `AppPaths`, `FileLog` |
| Windows | `PinningService`, `NotePin`, `TargetTracker`, `WindowFinder`, `TrayIcon`, `GlobalHotkey`, `SingleInstance` |
| App | `App` (start and stop), `Workspace` (all notes and windows), `NoteViewModel`, `NoteWindow`, `NoteEditor`, `ChecklistView`, `InkSurface`, `InkToolbar`, `InkExport` |

## MVVM here
**Model–View–ViewModel** separates what a note *is* (model), what a screen *shows* (view) and the glue between them (view model).

- **Model:** `Note` is an immutable record. An edit makes a new `Note`; nothing is changed in place. A background save can therefore read a note while the user keeps typing.
- **ViewModel:** `NoteViewModel` holds the current `Note`, its undo history and the visible tasks. It knows nothing about windows.
- **View:** `NoteWindow` handles only what is about the window: layout, shortcuts, position, pinning.

There is no dependency-injection container. `App.OnStartup` builds about a dozen objects by hand, in one readable place (decision D4).

## How a keystroke reaches the disk

```mermaid
sequenceDiagram
    participant E as NoteEditor
    participant V as NoteViewModel
    participant Q as SaveQueue
    participant D as SQLite
    E->>E: typing pause of 250 ms (or 1 s of steady typing)
    E->>V: Typed(new document)
    V->>V: undo step, new Note snapshot
    V->>Q: Enqueue(note)
    Q->>Q: pause of 500 ms (2 s at most)
    Q->>D: one transaction, newest snapshot only
    D-->>Q: committed, only now "saved"
```

One writer runs at a time and always takes the newest snapshot, so an old save can never overwrite a new edit. A failed save stays queued, is retried every 5 seconds, and the note says so.

## Editor rules
Each paragraph in the rich text box carries its block's ID in `Tag`. Reading the text back follows these rules:
- Splitting a line leaves two paragraphs with one ID. The half with text keeps it; the other gets a new one.
- Shift+Enter would put a line break *inside* a paragraph. Because one line is one task, it becomes a real new line.
- Pasted text is reduced to characters plus bold, italic and underline.
- The control's own undo is off. The note's snapshots replace it, so undo also works across a mode change.

## Handwriting
A note in Notepad or Both mode, or with ink in it, shows its text view inside an `InkSurface`: one scrolling page with paper below the text and ink above it. Strokes hold on to a line of text by its ID, and the space that keeps text clear of drawings is worked out, not stored. A plain note creates none of this. Details: [anchor-ink/architecture.md](anchor-ink/architecture.md).

## Threads
- **UI thread:** windows, view models, pinning. WinEvent callbacks arrive here because the hooks are installed here with a message loop.
- **Thread pool:** saving, and the daily backup.
- **Crossing back:** anything from another thread returns through `Dispatcher.BeginInvoke`.

## Start and stop
**Start:** find the data folder → check it is writable → single-instance check → open and check the database → theme → tray and shortcut → reopen notes → daily backup in the background, and again after the first save of each new day.

**Stop:** save everything → close windows (notes stay marked as open) → release hooks, shortcut, tray → close the database. When Windows signs out there is no time for questions, so the same steps run without any.

## Errors
Expected failures (a full disk, a read-only folder, a damaged file) are handled where they happen and explained to the user. Anything else reaches one handler in `App`, which saves first, logs the error type and stack trace, and gives up after repeated failures. Note text and window titles are never logged.
