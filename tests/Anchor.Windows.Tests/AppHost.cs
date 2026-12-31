using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Anchor.App.Services;
using Anchor.App.Views;
using Anchor.Core.Models;
using Anchor.Core.Services;
using Anchor.Infrastructure;
using Anchor.Infrastructure.Database;
using Anchor.Infrastructure.Logging;
using Anchor.Windows.Pinning;

namespace Anchor.Windows.Tests;

/// <summary>
/// The real windows, workspace and database on a throwaway folder. Keys are simulated inside this thread only,
/// so nothing is ever typed into another program.
/// </summary>
sealed class AppHost
{
    private static readonly Lazy<Dispatcher> Thread = new(StartThread);
    private static ThemeService _theme = null!;
    private static ContextMenu? _menu;
    private readonly SaveQueue _saves;
    private readonly PinningService _pinning = new();

    public string Folder { get; }
    public AppPaths Paths { get; }
    public SqliteNoteStore Store { get; }
    public Workspace Workspace { get; }
    public BackupService Backups { get; }

    private AppHost(string folder)
    {
        Folder = folder;
        Paths = AppPaths.Resolve(folder, folder);
        Paths.Prepare();
        var database = new NotesDatabase(Paths.Database);
        Backups = new BackupService(database, Paths.Backups);
        database.Initialize(() => { });
        Store = new SqliteNoteStore(database);
        var settings = new SettingsService(Store);
        _theme.Apply(settings.Current);
        settings.Changed += _theme.Apply;
        _saves = new SaveQueue(Store);
        Workspace = new Workspace(Store.LoadNotes(), _saves, settings, _theme, _pinning, new FileLog(Paths.Logs));
    }

    private static Dispatcher StartThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            // A plain Application, not Anchor's own: creating that one would start the real app on the real notes.
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Anchor;component/Themes/Controls.xaml") });
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly; // as the app does
            _theme = new ThemeService(app);
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => _menu = (ContextMenu)s));
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    public static Task Run(Func<AppHost, Task> test, string? folder = null)
    {
        var done = new TaskCompletionSource();
        Thread.Value.BeginInvoke(async () =>
        {
            var temporary = folder is null;
            folder ??= Path.Combine(Path.GetTempPath(), "anchor-test-" + Guid.NewGuid().ToString("N"));
            AppHost? host = null;
            Exception? failure = null;
            try
            {
                await Win.EarnFocusRights();
                host = new AppHost(folder);
                await test(host);
                await host.Stop();
            }
            catch (Exception e) { if (host is not null) { try { await host.Stop(); } catch (Exception) { } } failure = e; }
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (temporary && Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (Exception e) { failure ??= e; }
            // Reported last: the test may delete the folder at once, so the database must be closed by then.
            if (failure is null) done.SetResult(); else done.SetException(failure);
        });
        return done.Task;
    }

    private async Task Stop()
    {
        if (_menu is { } m) m.IsOpen = false;
        Workspace.CloseAllWindows();
        await _saves.FlushAsync();
        await _saves.DisposeAsync();
        _pinning.Dispose();
    }

    public IEnumerable<NoteWindow> Windows => Application.Current.Windows.OfType<NoteWindow>();
    public NoteWindow WindowOf(App.ViewModels.NoteViewModel n) => Windows.Single(w => w.Note == n);
    public Task<bool> Saved() => Workspace.SaveAll();
    public static Task Idle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;

    // ---- Input, seen only by this thread ----

    public static async Task Type(string text)
    {
        Assert.NotNull(Keyboard.FocusedElement);
        foreach (var c in text) TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, Keyboard.FocusedElement, c.ToString()));
        await Idle();
    }

    public static async Task Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        var before = new byte[256];
        GetKeyboardState(before);
        var held = (byte[])before.Clone();
        void Hold(ModifierKeys m, int either, int left) { if (modifiers.HasFlag(m)) held[either] = held[left] = 0x80; }
        Hold(ModifierKeys.Shift, 0x10, 0xA0); Hold(ModifierKeys.Control, 0x11, 0xA2); Hold(ModifierKeys.Alt, 0x12, 0xA4);
        SetKeyboardState(held);
        try
        {
            var target = Keyboard.FocusedElement as DependencyObject ?? throw new InvalidOperationException("nothing has the keyboard focus");
            var source = PresentationSource.FromDependencyObject(target);
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        }
        finally { SetKeyboardState(before); }
        await Idle();
    }

    /// <summary>Chooses from the menu that opened last, by its text without the access-key marks.</summary>
    public static async Task Choose(params string[] path)
    {
        ItemsControl level = _menu!;
        MenuItem? item = null;
        foreach (var step in path) level = item = level.Items.OfType<MenuItem>().Where(i => Name(i).StartsWith(step)).OrderBy(i => Name(i).Length).First();
        Assert.True(item!.IsEnabled, path[^1] + " is disabled");
        if (item.IsCheckable) item.IsChecked = !item.IsChecked; else item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        _menu!.IsOpen = false;
        await Idle();
    }

    private static string Name(MenuItem i) => i.Header.ToString()!.Replace("_", "");

    public static void OpenSubmenu(string text) => _menu!.Items.OfType<MenuItem>().Single(i => i.Header.ToString()!.Replace("_", "") == text).IsSubmenuOpen = true;

    public static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>Opens something modal and acts on it while it is open. The dialog is closed afterwards if it still is.</summary>
    public static async Task During<T>(Func<Task> open, Func<T, Task> act) where T : Window
    {
        var opening = Dispatcher.CurrentDispatcher.InvokeAsync(open).Task.Unwrap();
        T? dialog = null;
        Assert.True(await Ui.Until(() => (dialog = Application.Current.Windows.OfType<T>().FirstOrDefault(w => w.IsLoaded)) is not null), typeof(T).Name + " did not open");
        try { await act(dialog!); }
        finally { if (dialog!.IsVisible) dialog.Close(); }
        await opening;
    }

    // ---- Pictures ----

    public static string? ShotFolder => Environment.GetEnvironmentVariable("ANCHOR_SHOTS");

    /// <summary>Saves what every window of this thread, menus included, looks like. Does nothing unless ANCHOR_SHOTS is set.</summary>
    public static async Task Shot(string name)
    {
        if (ShotFolder is not { } folder) return;
        Directory.CreateDirectory(folder);
        await Task.Delay(180); // let fades finish
        var handles = PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => !s.IsDisposed && Win.IsWindowVisible(s.Handle)).Select(s => s.Handle).ToList();
        var n = 0;
        foreach (var h in handles)
        {
            Win.GetWindowRect(h, out var r);
            var (w, ht) = (r.R - r.L, r.B - r.T);
            if (w < 30 || ht < 20) continue;
            nint screen = GetDC(0), dc = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, w, ht), old = SelectObject(dc, bitmap);
            PrintWindow(h, dc, 2);
            SelectObject(dc, old);
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(0, screen);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0)));
            using var file = File.Create(Path.Combine(folder, $"{name}{(n++ == 0 ? "" : "-" + n)}.png"));
            png.Save(file);
        }
    }

    [DllImport("user32")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32")] static extern bool SetKeyboardState(byte[] state);
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32")] static extern bool PrintWindow(nint h, nint dc, uint flags);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
}
