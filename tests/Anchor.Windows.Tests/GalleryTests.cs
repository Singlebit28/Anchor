using System.Windows.Input;
using Anchor.App.Views;
using Anchor.Core.Models;

namespace Anchor.Windows.Tests;

/// <summary>Walks through every window and state. With ANCHOR_SHOTS=folder it also saves pictures for a visual review.</summary>
public class GalleryTests
{
    [Theory, InlineData(ThemeChoice.Light), InlineData(ThemeChoice.Dark)]
    public Task Every_window_opens_in(ThemeChoice theme) => AppHost.Run(async app =>
    {
        var t = theme.ToString().ToLower();
        app.Workspace.Settings.Update(s => s with { Theme = theme });

        var empty = app.Workspace.Create();
        await AppHost.Idle();
        await AppHost.Shot($"{t}-01-empty");
        app.Workspace.CloseNote(empty);

        var note = app.Workspace.Create();
        note.Title = "Trip to Puri";
        await AppHost.Idle();
        await AppHost.Type("Book the train before Friday");
        await AppHost.Press(Key.Enter);
        await AppHost.Type("Ask Riya about the guest house near the beach, and whether breakfast is included");
        await AppHost.Press(Key.Enter);
        await AppHost.Type("Pack sunscreen");
        await AppHost.Press(Key.Home, ModifierKeys.Shift);
        await AppHost.Shot($"{t}-02-text-selected");
        await AppHost.Press(Key.B, ModifierKeys.Control);
        await AppHost.Press(Key.P, ModifierKeys.Control);
        await AppHost.Shot($"{t}-03-pin-menu");
        await AppHost.Choose("Keep always on top");
        AppHost.Click(app.WindowOf(note).MoreButton);
        await AppHost.Shot($"{t}-04-more-menu");
        AppHost.OpenSubmenu("Colour");
        await AppHost.Shot($"{t}-04b-colour-menu");
        await AppHost.Choose("Find");
        await AppHost.Type("the");
        await AppHost.Shot($"{t}-05-find");
        await AppHost.Press(Key.Escape);

        await AppHost.Press(Key.L, ModifierKeys.Control | ModifierKeys.Shift);
        note.SetDone(note.Tasks[0].Id, true);
        await AppHost.Shot($"{t}-06-checklist");
        note.ClearCompleted();
        await AppHost.Shot($"{t}-07-notice");
        note.Notice = null;

        var n = 8;
        foreach (var look in new[] { new NoteAppearance { Color = NoteColor.Sand }, new() { Color = NoteColor.Sage, Compact = true }, new() { Color = NoteColor.Sky, Frosted = true, Opacity = 0.8 }, new() { Color = NoteColor.Lavender, FontSize = 20 } })
        {
            note.SetAppearance(look);
            await AppHost.Shot($"{t}-{n++:00}-{look.Color}");
        }
        note.SetAppearance(new());
        app.Workspace.Create(NoteKind.Checklist);
        await AppHost.Idle();
        await AppHost.Shot($"{t}-12-new-checklist");
        app.Workspace.Duplicate(note);
        app.Workspace.CloseNote(note);
        app.Workspace.ShowManager();
        await AppHost.Shot($"{t}-13-manager");
        app.Workspace.Trash(app.Workspace.Notes[^1]);
        app.Workspace.ShowManager(trash: true);
        await Task.Delay(250);
        await AppHost.Shot($"{t}-14-trash");
        app.Workspace.CloseAllWindows();

        note = app.Workspace.Create();
        await AppHost.Idle();
        await AppHost.Press(Key.P, ModifierKeys.Control);
        await AppHost.During<WindowPickerWindow>(() => AppHost.Choose("Pin to a window"), async picker =>
        {
            // Sample rows, so that a picture never contains the titles of the user's own windows.
            picker.Windows.ItemsSource = new[] { ("Weekend plans", "Chrome"), ("Report.docx", "Word"), ("Anchor, a window with a title that is much too long to fit on one line", "Visual Studio Code") }
                .Select(x => new WindowPickerWindow.Entry(null!, x.Item1, x.Item2, null)).ToList();
            picker.Windows.SelectedIndex = 0;
            await AppHost.Shot($"{t}-20-picker");
        });
        await AppHost.During<DialogWindow>(() => { DialogWindow.ConfirmIrreversible(null, app.Workspace.Theme, "Permanently delete “Trip to Puri”?", "This cannot be undone. Automatic backups from earlier days may still contain it.", "Delete permanently"); return Task.CompletedTask; }, _ => AppHost.Shot($"{t}-21-confirm"));
        await AppHost.During<DialogWindow>(() => { DialogWindow.Prompt(null, app.Workspace.Theme, "Rename note", "Trip to Puri"); return Task.CompletedTask; }, _ => AppHost.Shot($"{t}-22-rename"));
        app.Workspace.CloseAllWindows();

        var settings = new SettingsWindow(app.Workspace, app.Paths, app.Backups, _ => true, true);
        settings.Show();
        var tabs = (System.Windows.Controls.TabControl)settings.Content;
        for (var i = 0; i < tabs.Items.Count; i++)
        {
            tabs.SelectedIndex = i;
            await AppHost.Shot($"{t}-{15 + i}-settings");
        }
        settings.Close();
    });
}
