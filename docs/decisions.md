# Decisions

## D1 Notes stay independent top-level windows
**Problem** Pin notes to the desktop or a window without risking them. **Alternatives** SetParent, cross-process owner, WorkerW, topmost. **Chosen** Unowned window, z-order plus WinEvents. **Why** SetParent destroyed the note when the parent crashed; see [pinning.md](pinning.md). **Trade-off** We must maintain z-order ourselves, and for about one frame a newly activated target may cover its note.

## D2 One block list is the document in both modes
**Problem** Switch note ↔ checklist without losing or duplicating anything. **Alternatives** Separate text and task tables; matching by text. **Chosen** An immutable ordered list of blocks (stable ID, text, formatting runs, done, spacer). The mode only changes how it is shown. **Why** Conversion cannot lose data because nothing is converted. **Trade-off** The rich text editor's paragraphs must be mapped back to block IDs.

## D3 Undo by snapshots
**Problem** Undo must work across mode switches; `RichTextBox` undo dies when its document is replaced. **Chosen** Our own history of immutable snapshots; the control's undo is off. **Trade-off** Undo steps are typing bursts rather than single characters.

## D4 No DI container
**Problem** Wire services together. **Chosen** Constructor injection, composed by hand in `App.xaml.cs`. **Why** About a dozen objects; the wiring is readable in one place and needs no package.

## D5 Uniform window alpha instead of `AllowsTransparency`
See [pinning.md](pinning.md). **Trade-off** Text fades with the window.

## D6 Native tray icon
**Chosen** `Shell_NotifyIcon` directly. **Why** Avoids loading Windows Forms for one icon, and we need `TaskbarCreated` handling anyway.

## D7 Drawing without the graphics driver
**Problem** Memory is above the 50 MB target. **Tried** Collector settings (non-concurrent, no tiered PGO): no measurable difference at idle, so not used (later: D14). Software rendering: private memory for one note fell from 65 to 32 MB, working set from 127 to 96 MB, handles from about 1090 to 570, with no idle CPU cost. **Chosen** `ProcessRenderMode = SoftwareOnly`. **Why** Notes are small and mostly still, so there is little for a graphics card to do. **Trade-off** Redrawing a very large window costs more CPU. The remaining memory is the .NET runtime and WPF themselves.

## D8 Windows' own Fluent theme, with Anchor's accent
**Problem** Native-looking controls without a UI library. **Chosen** .NET's built-in Fluent dictionaries, plus our own colour tokens, menus and list rows. **Trade-off** WPF replaces those dictionaries itself, so they are found by address rather than by object, and the Windows accent has to be redirected brush by brush.

## D9 A folder, not a single trimmed file
WPF does not support trimming, and a single file must unpack native parts at first start. The installer and the zip are already one file each.

## D10 A place for each pin mode
A note remembers one position per mode, so unpinning it from the desktop returns it to where it floated.

## D11 Blank, untouched new notes are not kept
Opening a note by mistake and closing it would otherwise fill the list. A note that was ever edited, titled or changed is always kept, even if it is empty now.

## D12 User toggles are read from the toggle, not the click
**Problem** Screen readers tick a box without clicking it. Code listening to `Click` showed the tick and stored nothing. **Chosen** `ToggleBox` and `Menus.Item` react to the change itself. **Found by** the installer check, which works the app through UI Automation.

## D13 Renamed from Stickly to Anchor, with some old names kept
**Problem** Rename everything without losing notes or breaking upgrades (2026-12-23). **Chosen** Copy the old notes once at first start and leave the originals; see [database.md](database.md). **Kept on purpose**
- The installer's `AppId`: otherwise an upgrade would install a second program.
- `application_id` "STKL" in the notes file: otherwise existing notes and backups would be refused.
- The lock names `Local\Stickly-<hash>`: Stickly and Anchor then exclude each other on the same folder.
- `stickly.db`, `SticklyData`, `.sticklybackup` and the old program, shortcut and Run names, wherever old data or an old install is looked for.

**Trade-off** Two copies of the notes stay on the PC until the user deletes the old folder, and an upgraded program stays in a folder named `Stickly`.

## D14 No profile-guided recompilation
**Problem** In its first half minute of use, most of Anchor's CPU time was .NET recompiling code, not Anchor's own work. **Chosen** `TieredPGO` off. **Why** Starting and then typing for 10 s took 2.4 s of CPU instead of 4.4 s, with 15 MB less working set. Once warm, typing costs the same either way. **Trade-off** None measured; code that runs very hot for long could be slightly slower.

## D15 MIT License, and terms of use in the downloads
**Problem** Without a licence nobody may use the code, and Microsoft lets six files of the .NET runtime be passed on only to people who agree to terms protecting them. **Chosen** MIT for Anchor's own files; `assets/Terms-of-Use.txt` for the downloads, shown by setup and included in the zip. **Why** MIT is short and permissive, and leaves those files under their own terms. **Trade-off** One more page in setup; a silent install does not show it.

## D16 The Store version has its own data folder and a startup task
**Problem** In an MSIX, the `Run` key has no effect, and Windows treats `%LocalAppData%` specially: a file that already exists is changed in place, a new one goes to a private folder. With an installed Anchor's `anchor.db`, the `-wal` file with the newest changes would be in another place than the database. **Alternatives** Turning this redirection off needs another restricted permission (`unvirtualizedResources`), which Microsoft must approve. Declaring the startup task without a switch in Anchor needs no Windows API, but Settings would no longer show or change it. **Chosen** Notes in the package's `LocalState` folder, with older notes copied once by `LegacyData`; the `StartupTask` API through the target framework `net10.0-windows10.0.22000.0`. **Why** Database and `-wal` always stay together, and the switch works the same in every version. **Trade-off** Uninstalling deletes the notes, so the texts tell people to back up first. Every version grows by two Microsoft files, 26 MB unpacked and about 6.6 MB compressed; they are loaded only when the Store version needs them.

## D17 Handwriting lies over the text view and holds on to it
**Problem** Ink must be possible anywhere, also over text, while typed text must keep clear of drawings and stay as it was. **Alternatives** A transparent `InkCanvas` over the text box: text runs into drawings, and ink drifts when text reflows. A document of text and ink blocks: every text feature would have to be rebuilt, and ink over text needs a second layer anyway. **Chosen** One scrolling page with the unchanged text view and an ink layer. Each stroke holds on to a line, or to a character in it; the space below a drawing is worked out as paragraph spacing. **Why** Typed notes are not touched at all, and undo, moving and erasing need no layout code of their own. **Trade-off** Marks around several words are not reshaped when the lines break differently.

## D18 Strokes as rows in Anchor's own format, not ISF
**Problem** Ink has to be saved on a background thread, in the same transaction as the text, without rewriting a whole drawing for each stroke. **Alternatives** WPF's ISF, one blob per note. **Chosen** One row per stroke with a small versioned point format in `Core`. **Why** ISF needs WPF and its thread, and one damaged byte could cost the whole drawing; here it costs one stroke. **Trade-off** About 380 bytes a stroke, more than ISF needs, and a format of our own to keep.

## D19 PDF export writes pages as pictures, without a library
**Problem** Windows has no simple way to write a PDF without a print dialog. **Alternatives** A PDF library, tens of times larger than the need; printing to "Microsoft Print to PDF", which the user can remove. **Chosen** `PdfWriter`, about 80 lines: one picture per A4 page. **Trade-off** Text in the PDF cannot be searched.
