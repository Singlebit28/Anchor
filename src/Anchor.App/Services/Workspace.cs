using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Anchor.App.ViewModels;
using Anchor.App.Views;
using Anchor.Core.Models;
using Anchor.Core.Pinning;
using Anchor.Core.Services;
using Anchor.Infrastructure.Logging;
using Anchor.Windows.Display;
using Anchor.Windows.Pinning;

namespace Anchor.App.Services;

public enum ExportKind { Text, Markdown, Png, Pdf }

/// <summary>All notes and their windows. Every action a user can take on a note as a whole starts here.</summary>
public sealed class Workspace
{
    private readonly Dictionary<Guid, NoteWindow> _windows = [];
    private readonly SaveQueue _saves;
    private readonly PinningService _pinning;
    private readonly FileLog _log;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _displaySettled;
    private bool _closingAll;
    private NotesManagerWindow? _manager;
    private SettingsWindow? _settingsWindow;

    public Workspace(IEnumerable<Note> notes, SaveQueue saves, SettingsService settings, ThemeService theme, PinningService pinning, FileLog log)
    {
        (_saves, Settings, Theme, _pinning, _log) = (saves, settings, theme, pinning, log);
        foreach (var n in notes) Add(new NoteViewModel(n));
        saves.StateChanged += (state, error) => _ui.BeginInvoke(() => OnSaveState(state, error));
        _displaySettled = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _displaySettled.Tick += (_, _) => { _displaySettled.Stop(); foreach (var w in _windows.Values.ToList()) w.Replace(); _pinning.Refresh(); };
    }

    public ObservableCollection<NoteViewModel> Notes { get; } = [];
    public SettingsService Settings { get; }
    public ThemeService Theme { get; }
    public bool HasSaveProblem { get; private set; }

    /// <summary>Raised when notes were added, removed, opened, closed or changed.</summary>
    public event Action? Changed;

    /// <summary>The user closed the last open note.</summary>
    public event Action? LastNoteClosed;

    /// <summary>Asks the app to do something that affects the whole process.</summary>
    public Func<string, bool>? RestoreRequested { get; set; }

    private void Add(NoteViewModel vm)
    {
        vm.Changed += n => { _saves.Enqueue(n.Note); Changed?.Invoke(); };
        Notes.Add(vm);
    }

    // ---- Create, open, close ----

    public NoteViewModel Create(NoteKind? kind = null)
    {
        var s = Settings.Current;
        var now = DateTimeOffset.UtcNow;
        var note = new Note
        {
            Id = Guid.NewGuid(), Created = now, Modified = now, IsOpen = true,
            Input = s.Ink.DefaultMode, Paper = s.Ink.DefaultPaper, Appearance = s.DefaultAppearance, Pin = new PinSettings(Locked: s.DefaultLocked),
        }.WithKind(kind ?? s.DefaultKind);
        var vm = new NoteViewModel(note);
        Add(vm);
        _saves.Enqueue(note);
        Open(vm);
        if (s.DefaultPinMode != PinMode.Floating) _windows[vm.Id].ApplyDefaultPin(s.DefaultPinMode);
        Changed?.Invoke();
        return vm;
    }

    public void Open(NoteViewModel vm, bool activate = true)
    {
        if (vm.IsDeleted) return;
        if (!_windows.TryGetValue(vm.Id, out var window))
        {
            EnsureInk(vm);
            window = _windows[vm.Id] = new NoteWindow(vm, this, Theme, _pinning);
            window.Reveal(activate);
            window.RestorePin();
            if (!vm.Note.IsOpen) vm.Update(vm.Note with { IsOpen = true });
            if (activate) window.Reveal(true); // pinning can briefly hide the window, which drops the focus
        }
        else window.Reveal(activate);
    }

    /// <summary>The handwriting of closed notes stays in the file. If it cannot be read, the note works without it and the file keeps it.</summary>
    private void EnsureInk(NoteViewModel vm)
    {
        if (vm.Ink.IsLoaded) return;
        try { vm.SwapInk(_saves.LoadInk(vm.Id)); }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _log.Error("Handwriting could not be read", e);
            vm.Notice = new Notice("The handwriting in this note could not be read. It is still in the notes file. Close and open the note to try again.", IsError: true);
            return;
        }
        if (vm.Ink.Damaged.Length is > 0 and var n) vm.Notice = new Notice($"{n} damaged {(n == 1 ? "stroke" : "strokes")} of handwriting cannot be shown. The notes file keeps what is left of them.", IsError: true);
    }

    public bool IsOpen(NoteViewModel vm) => _windows.ContainsKey(vm.Id);
    public bool HasOpenNotes => _windows.Count > 0;

    public void CloseNote(NoteViewModel vm) { if (_windows.TryGetValue(vm.Id, out var w)) w.Close(); }

    internal void OnWindowClosed(NoteWindow window)
    {
        var vm = window.Note;
        _windows.Remove(vm.Id);
        if (_closingAll) return; // the note stays marked as open, so it returns on the next start
        vm.ForgetHistory();
        vm.Notice = null;
        // A new note closed without ever being written in has nothing to keep.
        if (!vm.IsDeleted && vm.Note.IsBlank && string.IsNullOrWhiteSpace(vm.Title) && vm.Note.Modified == vm.Note.Created) _ = Forget([vm]);
        else if (vm.Note.IsOpen) vm.Update(vm.Note with { IsOpen = false });
        Changed?.Invoke();
        if (_windows.Count == 0) LastNoteClosed?.Invoke();
    }

    public void OpenPrevious() { foreach (var vm in Notes.Where(n => n.Note.IsOpen && !n.IsDeleted).ToList()) Open(vm, activate: false); }

    // ---- Whole-note actions ----

    public void Duplicate(NoteViewModel source)
    {
        source.Flush();
        EnsureInk(source);
        var now = DateTimeOffset.UtcNow;
        var n = source.Note;
        if (!n.Ink.IsLoaded) return; // a copy without its handwriting would look complete; the notice says why
        var document = n.Document.Duplicate();
        var vm = new NoteViewModel(n with
        {
            Id = Guid.NewGuid(), Title = n.Title.Length > 0 ? n.Title + " copy" : "", Document = document, Ink = InkDocument.Loaded(n.Ink.Rebind(n.Document, document).Strokes), Created = now, Modified = now.AddTicks(1),
            Pin = new PinSettings(Locked: n.Pin.Locked), Placements = n.Placements.Clear(), IsOpen = true,
        });
        Add(vm);
        _saves.Enqueue(vm.Note);
        Open(vm);
        Changed?.Invoke();
    }

    public void Trash(NoteViewModel vm)
    {
        vm.Flush();
        vm.Update(vm.Note with { Deleted = DateTimeOffset.UtcNow, IsOpen = false });
        CloseNote(vm);
        Changed?.Invoke();
    }

    public void Recover(NoteViewModel vm) { vm.Update(vm.Note with { Deleted = null }); Changed?.Invoke(); }

    /// <summary>Deletes for good. The caller has already asked the user.</summary>
    public async Task<bool> Forget(IReadOnlyCollection<NoteViewModel> notes)
    {
        if (!await _saves.DeletePermanentlyAsync([.. notes.Select(n => n.Id)])) return false;
        foreach (var n in notes) Notes.Remove(n);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Brings the open notes to the front. Returns false if none can be seen, because their windows are minimized.</summary>
    public bool ShowAll()
    {
        foreach (var w in _windows.Values.ToList()) w.Reveal(false);
        var front = _pinning.BringAllToFront();
        if (front != 0) WindowPlacer.Activate(front);
        return front != 0;
    }

    public void HideAll() { foreach (var w in _windows.Values) w.Conceal(); }

    public int RecoverOffScreen()
    {
        var lost = _windows.Values.Where(w => w.IsOffScreen).ToList();
        lost.ForEach(w => w.ResetPosition());
        return lost.Count;
    }

    /// <summary>Opens a note if needed and brings it somewhere visible.</summary>
    public void Locate(NoteViewModel vm)
    {
        Open(vm);
        if (_windows[vm.Id].IsOffScreen) _windows[vm.Id].ResetPosition();
    }

    public void ResetPosition(NoteViewModel vm) { Open(vm); _windows[vm.Id].ResetPosition(); }

    public void ResetAllPositions() { foreach (var w in _windows.Values.ToList()) w.ResetPosition(); }

    public void OnDisplaysChanged() { _displaySettled.Stop(); _displaySettled.Start(); }

    /// <summary>Upper right of the main screen, stepping down and left so new notes do not cover each other.</summary>
    internal PixelRect NextPlace()
    {
        var m = Placement.Primary(Monitors.All());
        int Px(double v) => (int)Math.Round(v * m.Scale);
        var (w, h) = (Math.Min(Px(WindowPlacement.DefaultWidth), m.WorkArea.Width), Math.Min(Px(WindowPlacement.DefaultHeight), m.WorkArea.Height));
        var taken = _windows.Values.Select(x => x.TopLeft).ToHashSet();
        for (var i = 0; i < 40; i++)
        {
            var r = Placement.Clamp(new PixelRect(m.WorkArea.Right - w - Px(48 + i % 12 * 32), m.WorkArea.Top + Px(48 + i % 12 * 32), w, h), m.WorkArea);
            if (!taken.Any(t => Math.Abs(t.X - r.Left) < Px(16) && Math.Abs(t.Y - r.Top) < Px(16))) return r;
        }
        return Placement.Clamp(new PixelRect(m.WorkArea.Left + Px(48), m.WorkArea.Top + Px(48), w, h), m.WorkArea);
    }

    // ---- Saving ----

    public void FlushEditors() { foreach (var w in _windows.Values.ToList()) w.Note.Flush(); }

    public Task<bool> SaveAll() { FlushEditors(); return _saves.FlushAsync(); }

    public async Task SaveNow(NoteViewModel vm)
    {
        vm.Flush();
        _saves.Enqueue(vm.Note);
        if (!await _saves.FlushAsync()) return;
        var saved = new Notice("Saved.");
        vm.Notice = saved;
        await Task.Delay(4000);
        if (ReferenceEquals(vm.Notice, saved)) vm.Notice = null; // not a newer message
    }

    /// <summary>Once everything is stored, the handwriting of closed notes can leave memory. Notes change only on this thread, so nothing newer can be lost.</summary>
    private void ReleaseInk()
    {
        if (!_saves.IsIdle) return;
        foreach (var n in Notes.Where(n => n.Ink is { IsLoaded: true } i && i.Count + i.Damaged.Length > 0 && !_windows.ContainsKey(n.Id))) n.SwapInk(InkDocument.Stored(n.Ink.Count + n.Ink.Damaged.Length));
    }

    private void OnSaveState(SaveState state, Exception? error)
    {
        if (state == SaveState.Saved) ReleaseInk();
        const string message = "Your latest changes are not saved yet. Anchor keeps trying.";
        if (state == SaveState.Failed)
        {
            if (!HasSaveProblem) _log.Error("Saving failed", error!);
            HasSaveProblem = true;
            foreach (var w in _windows.Values) w.Note.Notice = new Notice(message, "Try again", () => _ = _saves.FlushAsync(), IsError: true);
        }
        else if (state == SaveState.Saved && HasSaveProblem)
        {
            HasSaveProblem = false;
            foreach (var n in Notes.Where(n => n.Notice?.Text == message)) n.Notice = null;
        }
    }

    public void CloseAllWindows()
    {
        _closingAll = true;
        foreach (var w in _windows.Values.ToList()) w.Close();
        _manager?.Close();
        _settingsWindow?.Close();
        _closingAll = false;
    }

    // ---- Export ----

    public MenuItem ExportMenu(NoteViewModel vm, Window owner) => Menus.Group("_Export",
        Menus.Item("Plain _text (.txt)…", () => Export(vm, ExportKind.Text, owner)), Menus.Item("_Markdown (.md)…", () => Export(vm, ExportKind.Markdown, owner)),
        Menus.Item("_Picture (.png)…", () => Export(vm, ExportKind.Png, owner)), Menus.Item("P_DF (.pdf)…", () => Export(vm, ExportKind.Pdf, owner)));

    private void Export(NoteViewModel vm, ExportKind kind, Window owner)
    {
        vm.Flush();
        EnsureInk(vm);
        if (!vm.Ink.IsLoaded) { DialogWindow.Ask(owner, Theme, "The note could not be exported.", vm.Notice?.Text ?? "", "OK"); return; } // never a file that lacks the handwriting without saying so
        var ink = vm.Ink.Count > 0;
        if (kind == ExportKind.Text && ink && !DialogWindow.Confirm(owner, Theme, "Plain text cannot hold handwriting", "Only the typed text will be in the file. Choose Picture, PDF or Markdown to keep the handwriting too.", "Export the text")) return;
        var paper = kind is ExportKind.Png or ExportKind.Pdf && vm.Note.Paper.Style != PaperStyle.Blank ? DialogWindow.Ask(owner, Theme, "Include the paper lines?", "The handwriting and the text are exported either way.", "With lines", "Without lines", "Cancel") : 1;
        if (paper is 2 or -1) return;
        var (ext, filter) = kind switch { ExportKind.Markdown => (".md", "Markdown|*.md"), ExportKind.Png => (".png", "Picture|*.png"), ExportKind.Pdf => (".pdf", "PDF|*.pdf"), _ => (".txt", "Text|*.txt") };
        var dialog = new SaveFileDialog { FileName = NoteExporter.FileName(vm.Note, ext, new HashSet<string>()), DefaultExt = ext, Filter = filter };
        if (dialog.ShowDialog(owner) != true) return;
        TryFile(owner, "The note could not be exported.", () => Write(vm.Note, kind, dialog.FileName, paper == 0));
        ReleaseInk();
    }

    /// <summary>Markdown keeps handwriting as a picture of the whole note beside the file. Returns the number of files.</summary>
    internal int Write(Note note, ExportKind kind, string path, bool paper)
    {
        switch (kind)
        {
            case ExportKind.Png: return InkExport.SavePng(note, Settings, path, paper).Count;
            case ExportKind.Pdf: InkExport.SavePdf(note, Settings, path, paper); return 1;
            case ExportKind.Text: File.WriteAllText(path, NoteExporter.ToText(note)); return 1;
        }
        var text = NoteExporter.ToMarkdown(note);
        IReadOnlyList<string> pictures = [];
        if (note.Ink.Count > 0)
        {
            pictures = InkExport.SavePng(note, Settings, PictureFor(path), paper: true);
            text += "\r\n" + string.Concat(pictures.Select(p => $"![Handwriting](<{Path.GetFileName(p)}>)\r\n"));
        }
        File.WriteAllText(path, text);
        return 1 + pictures.Count;
    }

    /// <summary>A name for a picture beside an exported file that no other file has. The user did not choose it, so it must not replace anything.</summary>
    private static string PictureFor(string path)
    {
        var picture = Path.ChangeExtension(path, ".png");
        for (var i = 2; File.Exists(picture); i++) picture = Path.ChangeExtension(path, null) + $" ({i}).png";
        return picture;
    }

    /// <summary>Exports every note that is not in the Trash into a new folder, so existing files are never overwritten.</summary>
    public void ExportAll(bool markdown, Window owner)
    {
        FlushEditors();
        var dialog = new OpenFolderDialog { Title = "Choose where to put the exported notes" };
        if (dialog.ShowDialog(owner) != true) return;
        var folder = Path.Combine(dialog.FolderName, $"Anchor export {DateTime.Now:yyyy-MM-dd HHmmss}");
        var count = 0;
        if (!TryFile(owner, "The notes could not be exported.", () => count = WriteAll(folder, markdown))) return;
        DialogWindow.Ask(owner, Theme, $"Exported {count} notes", folder, "OK");
    }

    /// <returns>The number of notes.</returns>
    internal int WriteAll(string folder, bool markdown)
    {
        Directory.CreateDirectory(folder);
        var (taken, count) = (new HashSet<string>(), 0);
        foreach (var n in Notes.Where(n => !n.IsDeleted).Select(n => n.Ink.IsLoaded ? n.Note : n.Note with { Ink = _saves.LoadInk(n.Id) }))
        {
            var path = Path.Combine(folder, NoteExporter.FileName(n, markdown ? ".md" : ".txt", taken));
            Write(n, markdown ? ExportKind.Markdown : ExportKind.Text, path, true);
            if (!markdown && n.Ink.Count > 0) Write(n, ExportKind.Png, PictureFor(path), true); // text cannot hold handwriting, so nothing is left out in silence
            count++;
        }
        return count;
    }

    public bool TryFile(Window? owner, string failure, Action action)
    {
        try { action(); return true; }
        catch (Exception e)
        {
            _log.Error(failure, e);
            DialogWindow.Ask(owner, Theme, failure, e.Message, "OK");
            return false;
        }
    }

    // ---- Other windows ----

    public void ShowManager(bool trash = false)
    {
        if (_manager is null) { _manager = new NotesManagerWindow(this); _manager.Closed += (_, _) => _manager = null; }
        if (trash) _manager.ShowTrash();
        Front(_manager);
    }

    /// <param name="tab">The heading of the page to open on.</param>
    public void ShowSettings(string? tab = null)
    {
        if (_settingsWindow is null) { _settingsWindow = ((App)Application.Current).CreateSettingsWindow(); _settingsWindow.Closed += (_, _) => _settingsWindow = null; }
        if (tab is not null) _settingsWindow.ShowTab(tab);
        Front(_settingsWindow);
    }

    private static void Front(Window w)
    {
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }
}
