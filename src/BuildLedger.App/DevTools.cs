using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BuildLedger.App.Services;
using BuildLedger.App.ViewModels;
using BuildLedger.Core;
using BuildLedger.Core.Models;

namespace BuildLedger.App;

/// <summary>
/// Headless screenshot mode for checking layouts:
/// <c>BuildLedger.exe --root D:\tmp\bl --demo --page project:@1 --screenshot out.png [--theme verdant] [--size 1440x900] [--overlay palette]</c>.
/// Ids may be placeholders: <c>project:@2</c> (n-th project), <c>entry:@character</c> (first entry of a kind), <c>tags:@1</c>.
/// </summary>
static class DevTools
{
    public static async void RunScreenshot(MainWindow window, StartupArgs args)
    {
        var output = Path.GetFullPath(args.Screenshot!);
        try
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -40000;
            window.Top = -40000;
            window.Width = args.Width;
            window.Height = args.Height;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Show();

            if (args.Page != null && Resolve(args.Page) is { } route) AppServices.Main.Navigate(route, record: false);
            await Settle(700);
            await OpenOverlay(args.Overlay);
            await Settle(1600);

            if (Environment.GetEnvironmentVariable("BL_DUMP") is { Length: > 0 } dumpType) DumpTree(window, dumpType, output + ".tree.txt");

            int w = (int)Math.Round(window.ActualWidth), h = (int)Math.Round(window.ActualHeight);
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(window);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using (var fs = File.Create(output)) enc.Save(fs);
            Log.Info($"Screenshot saved to {output}");
        }
        catch (Exception ex)
        {
            Log.Error("Screenshot failed", ex);
            File.WriteAllText(output + ".error.txt", ex.ToString());
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    /// <summary>Writes WPF binding and resource errors to <c>&lt;screenshot&gt;.bindings.txt</c> (empty file = clean page).</summary>
    public static void TraceBindings(string screenshot)
    {
        var file = Path.GetFullPath(screenshot) + ".bindings.txt";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "");
        }
        catch
        {
            return;
        }
        var listener = new FileTraceListener(file);
        PresentationTraceSources.Refresh();
        foreach (var source in new[] { PresentationTraceSources.DataBindingSource, PresentationTraceSources.ResourceDictionarySource })
        {
            source.Listeners.Add(listener);
            source.Switch.Level = SourceLevels.Warning;
        }
    }

    sealed class FileTraceListener(string file) : TraceListener
    {
        readonly HashSet<string> _seen = [];
        string _prefix = "";

        public override void Write(string? message) => _prefix += message;

        public override void WriteLine(string? message)
        {
            var line = _prefix + message;
            _prefix = "";
            if (!_seen.Add(line)) return;
            try
            {
                File.AppendAllText(file, line + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }

    /// <summary>Dev aid: writes the visual tree under the first element of a type (with sizes) to a text file.</summary>
    static void DumpTree(Visual root, string typeName, string file)
    {
        Visual? Find(Visual v)
        {
            if (v.GetType().Name == typeName) return v;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
                if (VisualTreeHelper.GetChild(v, i) is Visual c && Find(c) is { } hit) return hit;
            return null;
        }
        var sb = new System.Text.StringBuilder();
        void Walk(Visual v, int depth)
        {
            var name = v is FrameworkElement fe ? $"{v.GetType().Name} '{fe.Name}' {fe.ActualWidth:0.#}x{fe.ActualHeight:0.#} margin={fe.Margin} " +
                $"min={fe.MinHeight:0.#} vis={fe.Visibility}" + (v is System.Windows.Controls.Control c ? $" pad={c.Padding} font={c.FontSize}" : "") : v.GetType().Name;
            sb.AppendLine(new string(' ', depth * 2) + name);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
                if (VisualTreeHelper.GetChild(v, i) is Visual c2) Walk(c2, depth + 1);
        }
        if (Find(root) is { } start) Walk(start, 0); else sb.AppendLine("not found");
        File.WriteAllText(file, sb.ToString());
    }

    static async Task Settle(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            await Task.Delay(50);
        }
    }

    static async Task OpenOverlay(string? overlay)
    {
        var main = AppServices.Main;
        var ledger = AppServices.Ledger;
        switch (overlay)
        {
            case "palette":
                main.OpenPaletteCommand.Execute(null);
                if (main.Palette != null) main.Palette.Query = "ka";
                break;
            case "newentry":
                _ = main.NewEntryAsync(EntryKinds.Character, main.ActiveProjectId);
                break;
            case "newproject":
                main.NewProjectCommand.Execute(null);
                break;
            case "confirm":
                _ = AppServices.Dialogs.ConfirmAsync("Delete forever?", "\u201CKael Varn\u201D will be removed from Build Ledger. Its files go to the Windows Recycle Bin.", "Delete forever", danger: true);
                break;
            case "toast":
                AppServices.Toasts.Undoable("\u201COld sketch.png\u201D moved to Discards", () => { });
                AppServices.Toasts.Success("Added 3 files");
                break;
            case "scrambles":
            {
                main.IsScramblesOpen = true;
                if (main.Scrambles.Items.Count == 0)
                {
                    main.Scrambles.AddSnippet("Sera hums the lullaby her mother sang: the only time the flames go quiet.");
                    var images = ledger.GetRecentImages(2).Select(x => x.Path).Where(File.Exists).ToList();
                    if (images.Count > 0) await main.Scrambles.AcceptFilesAsync(images);
                    main.Scrambles.AddSnippet("What if the Hollow King was the first Ember Knight?");
                }
                break;
            }
            case "animatic":
            {
                if (main.CurrentPage is not EntryViewModel ev || ev.Storyboard.Panels.Count == 0) break;
                var sb = ev.Storyboard;
                sb.PlayCommand.Execute(sb.Panels.FirstOrDefault(p => p.Dialogue.Length > 0) ?? sb.Panels[0]);
                break;
            }
            case "newpanel":
            {
                // "Start a storyboard" from the entry menu, then an empty panel and a deleted one (exercises the real commands).
                if (main.CurrentPage is not EntryViewModel ev) break;
                ev.BuildMenu().FirstOrDefault(m => m.Header == "Start a storyboard")?.Command?.Execute(null);
                ev.Storyboard.AddPanelCommand.Execute(null);
                ev.Storyboard.AddPanelCommand.Execute(null);
                ev.Storyboard.DeleteCommand.Execute(ev.Storyboard.Panels.LastOrDefault());
                break;
            }
            case "panel":
            {
                if (main.CurrentPage is not EntryViewModel ev || ev.Storyboard.Panels.Count < 2) break;
                ev.Storyboard.Selected = ev.Storyboard.Panels[1];
                break;
            }
            case "rename":
            {
                if (main.CurrentPage is not EntryViewModel ev) break;
                var hits = ledger.FindRenameReferences(ev.Entry, ev.Entry.Title, "Kael Ashborn");
                _ = AppServices.Dialogs.ShowAsync(new RenameReferencesDialog(ev.Entry.Title, "Kael Ashborn", hits));
                break;
            }
            case "flow":
                if (main.CurrentPage is ProjectViewModel { Story: { } flowStory }) flowStory.View = StoryViewModel.FlowView;
                break;
            case "storycard" or "ideas":
            {
                if (main.CurrentPage is not ProjectViewModel { Story: { } story } pv) break;
                if (overlay == "ideas")
                {
                    story.ShowIdeasCommand.Execute(null);
                    story.DrawQuestionCommand.Execute(null);
                    story.RollWhatIfCommand.Execute(null);
                    story.RollTwistCommand.Execute(null);
                    break;
                }
                var choice = ledger.GetCards(pv.Project.Id).FirstOrDefault(c => c.Kind == StoryCardKinds.Choice);
                if (choice != null) story.ShowCard(choice.Id);
                break;
            }
            case "tray-files":
                if (main.CurrentPage is ProjectViewModel { Board: { } board })
                {
                    board.IsTrayOpen = true;
                    board.TrayTab = BoardViewModel.TrayFilesTab;
                }
                break;
            case "lightbox" or "editor":
            {
                var (asset, path) = ledger.GetRecentImages(1).FirstOrDefault();
                if (asset == null) break;
                if (overlay == "editor") main.OpenEditor(asset);
                else
                {
                    var item = new AssetItem(asset, path, null);
                    main.OpenLightbox([item], item);
                }
                break;
            }
        }
        await Task.CompletedTask;
    }

    static NavRoute? Resolve(string page)
    {
        var r = NavRoute.Parse(page);
        if (r?.Id is not { } id || !id.StartsWith('@')) return r;
        var key = id[1..];
        var ledger = AppServices.Ledger;
        string? resolved = null;
        switch (r.Page)
        {
            case PageIds.Project:
                resolved = ledger.GetProjects().ElementAtOrDefault((int.TryParse(key, out var n) ? n : 1) - 1)?.Id;
                break;
            case PageIds.Entry:
            {
                var all = ledger.GetProjects().SelectMany(p => ledger.GetProjectEntries(p.Id)).Concat(ledger.GetAllPrompts()).ToList();
                var ofKind = all.Where(e => e.Kind == key).ToList();
                var counts = ledger.CountAssets(ofKind.Select(e => e.Id));
                resolved = ofKind.OrderByDescending(e => counts.GetValueOrDefault(e.Id)).FirstOrDefault()?.Id;
                break;
            }
            case PageIds.Tags:
                resolved = ledger.GetTags().FirstOrDefault()?.Id;
                break;
        }
        return r with { Id = resolved };
    }
}
