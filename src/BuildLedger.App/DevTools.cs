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
            CheckCaptionBand(window, output + ".caption.txt");

            // Reference windows are photographed on their own.
            FrameworkElement shot = args.Overlay?.StartsWith("ref") == true && ReferenceWindows.Last is { } refWindow ? refWindow : window;
            // A popup is a window of its own: photograph the open one.
            if (args.Overlay?.EndsWith("picker") == true)
                shot = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
                    .Select(src => src.RootVisual).OfType<FrameworkElement>().LastOrDefault(v => v is not Window && v.ActualWidth > 0) ?? shot;
            int w = (int)Math.Round(shot.ActualWidth), h = (int)Math.Round(shot.ActualHeight);
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(shot);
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

    /// <summary>
    /// Controls in the window's title-bar band that a click would not reach: Windows takes a click there for the
    /// title bar (a drag) unless the element under the mouse opts in with WindowChrome.IsHitTestVisibleInChrome.
    /// Written to <c>&lt;screenshot&gt;.caption.txt</c> (empty file = every control there is clickable).
    /// </summary>
    static void CheckCaptionBand(Window window, string file)
    {
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(window) is not { } chrome) return;
        double band = chrome.CaptionHeight + chrome.ResizeBorderThickness.Top;
        var problems = new List<string>();
        void Visit(DependencyObject d)
        {
            if (d is FrameworkElement { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } fe
                && d is System.Windows.Controls.Primitives.ButtonBase or System.Windows.Controls.Primitives.TextBoxBase
                    or System.Windows.Controls.ComboBox or System.Windows.Controls.ListBoxItem or System.Windows.Controls.Slider)
            {
                var center = fe.TransformToAncestor(window).Transform(new Point(fe.ActualWidth / 2, fe.ActualHeight / 2));
                // Only what is on top there (a page under an overlay cannot be clicked anyway), and not a control that
                // is left to the title bar on purpose (it sets the property itself, e.g. the crumb of the page shown).
                var source = DependencyPropertyHelper.GetValueSource(fe, System.Windows.Shell.WindowChrome.IsHitTestVisibleInChromeProperty).BaseValueSource;
                if (center.Y < band && source is (BaseValueSource.Default or BaseValueSource.Inherited)
                    && window.InputHitTest(center) is DependencyObject hit && Infrastructure.Visuals.IsInside(hit, fe)
                    && !System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome((IInputElement)hit))
                {
                    var label = fe.ToolTip as string ?? (fe as System.Windows.Controls.ContentControl)?.Content as string ?? fe.Name;
                    problems.Add($"{fe.GetType().Name} \"{label}\" at {center.X:0},{center.Y:0}");
                }
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Visit(VisualTreeHelper.GetChild(d, i));
        }
        try
        {
            Visit(window);
            File.WriteAllLines(file, problems);
        }
        catch (Exception ex)
        {
            File.WriteAllText(file, "The check failed: " + ex.Message);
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
                main.Scrambles.Pile = ScrapPiles.Scraps;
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
            case "notes-edit" when main.CurrentPage is EntryViewModel entry && entry.Notes.Count >= 3:
            {
                // A note added, one moved to the top, one deleted (its undo toast shows), the new one in split view.
                entry.ReorderNotesCommand.Execute(new ReorderArgs(entry.Notes[^1], entry.Notes[0], false));
                entry.DeleteNoteCommand.Execute(entry.Notes[2]);
                entry.AddNoteCommand.Execute(null);
                entry.SelectedNote!.Title = "Rivals";
                entry.SelectedNote.Text = "- [[The Hollow King]], who wants Seraphine's flame\n- Captain Mirel, who took his oath from him\n\nNever forgives, *never forgets*.";
                entry.NotesMode = "split";
                break;
            }
            case "section-editor":
            {
                var pid = main.ActiveProjectId ?? ledger.GetProjects().FirstOrDefault()?.Id;
                if (pid == null) break;
                var dlg = new SectionEditorDialog(pid);
                dlg.Starts[0].Apply.Execute(null);
                _ = AppServices.Dialogs.ShowAsync(dlg);
                break;
            }
            case "custom-section" or "custom-entry":
            {
                var p = ledger.GetProjects().FirstOrDefault();
                if (p == null) break;
                var scenes = ledger.GetSections(p.Id).FirstOrDefault(s => s.Plural == "Scenes");
                if (scenes == null)
                {
                    var preset = SectionPresets.All[0];
                    scenes = ledger.AddSection(p.Id, new ProjectSection
                    {
                        Singular = preset.Singular, Plural = preset.Plural, Glyph = preset.Glyph, Color = preset.Color, Description = preset.Description,
                        Parts = preset.Parts, Fields = preset.Fields, Collections = preset.Collections,
                    });
                    var first = ledger.CreateEntry(p.Id, scenes.Id, "The ruins at dawn");
                    first.Summary = "Kael finds Seraphine under the collapsed bell tower.";
                    var fields = ledger.GetFields(first.Id).ToList();
                    foreach (var f in fields)
                        f.Value = f.Label switch { "Location" => "[[Duskhollow]]", "Time of day" => "Dawn", "Characters" => "[[Kael Varn]], [[Seraphine Vale]]", "Mood" => "Quiet dread", _ => f.Value };
                    ledger.SaveEntry(first, fields);
                    ledger.CreateEntry(p.Id, scenes.Id, "Ambush on the burning road");
                    ledger.CreateEntry(p.Id, scenes.Id, "The Hollow King speaks");
                }
                if (overlay == "custom-entry")
                {
                    if (ledger.GetProjectEntries(p.Id, scenes.Id).FirstOrDefault() is { } scene) main.OpenEntry(scene.Id);
                }
                else main.Navigate(new NavRoute(PageIds.Project, p.Id, scenes.Id));
                break;
            }
            case "scrambles-sections":
            {
                main.Scrambles.Pile = ScrapPiles.Scraps;
                main.IsScramblesOpen = true;
                SeedScrapSections(ledger);
                main.Scrambles.Reload();
                break;
            }
            case "scrambles-prompts":
            {
                // The drawer on its prompts, sorted into sections, with names, {{variables}} and uses.
                SeedPromptSnippets(ledger);
                main.Scrambles.Pile = ScrapPiles.Prompts;
                main.IsScramblesOpen = true;
                main.Scrambles.Reload();
                break;
            }
            case "scrambles-page":
            {
                // Both piles filled; the page itself comes from --page scrambles:prompts (or :scraps).
                SeedScrapSections(ledger);
                SeedPromptSnippets(ledger);
                if (main.CurrentPage is not ScramblesPageViewModel) main.OpenScramblesPage(ScrapPiles.Prompts);
                main.Scrambles.Reload();
                break;
            }
            case "snippet-dialog":
            {
                SeedPromptSnippets(ledger);
                main.Scrambles.Reload();
                _ = main.Scrambles.WriteIn(ScrapPiles.Prompts);
                await Settle(300);
                if (AppServices.Dialogs.Current is SnippetDialog dialog)
                {
                    dialog.Text = "{{character}} standing in {{place}}, painterly concept art, broad brush strokes, warm rim light";
                    dialog.Name = "Character in a place";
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
            case "cover-picker":
                if (main.CurrentPage is EntryViewModel coverOf) coverOf.IsCoverPickerOpen = true;
                break;
            case "select" or "rename-card":
            {
                var g = (main.CurrentPage as EntryViewModel)?.Gallery;
                if (g == null || g.Items.Count == 0) break;
                if (overlay == "rename-card")
                {
                    g.BeginRename(g.Items[0]);
                    g.Items[0].RenameText = "Kael turnaround final";
                    break;
                }
                g.Click(g.Items[0], System.Windows.Input.ModifierKeys.None);
                foreach (var extra in g.Items.Skip(1).Take(2)) g.Click(extra, System.Windows.Input.ModifierKeys.Control);
                break;
            }
            case "ref-picture" or "ref-sheet" or "ref-strip":
            {
                if (overlay == "ref-sheet" && main.CurrentPage is EntryViewModel sheetOf)
                {
                    ReferenceWindows.OpenEntry(sheetOf.Entry);
                    break;
                }
                var pictures = ledger.GetRecentImages(overlay == "ref-strip" ? 5 : 1)
                    .Where(x => File.Exists(x.Path))
                    .Select(x => new RefPicture(x.Path, x.Asset.FileName, x.Asset.Id, x.Asset.Width, x.Asset.Height)).ToList();
                ReferenceWindows.OpenPictures(pictures, 0, "Kael Varn");
                break;
            }
            case "lightbox-rename":
            {
                var (asset, path) = ledger.GetRecentImages(1).FirstOrDefault();
                if (asset == null) break;
                var item = new AssetItem(asset, path, null);
                main.OpenLightbox([item], item);
                main.Lightbox?.BeginRenameCommand.Execute(null);
                break;
            }
            case "lightbox-zoom":
            {
                // Zoomed past 100% (Ctrl+wheel does the same where the pointer is).
                var (asset, path) = ledger.GetRecentImages(1).FirstOrDefault();
                if (asset == null) break;
                var item = new AssetItem(asset, path, null);
                main.OpenLightbox([item], item);
                await Settle(900);
                main.Lightbox?.ZoomActualCommand.Execute(null);
                main.Lightbox?.ZoomInCommand.Execute(null);
                break;
            }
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

    /// <summary>Demo scraps in two sections (once).</summary>
    static void SeedScrapSections(Ledger ledger)
    {
        if (ledger.GetScrapSections().Count > 0) return;
        var poses = ledger.AddScrapSection("Poses");
        var ideas = ledger.AddScrapSection("Ideas");
        var images = ledger.GetRecentImages(3).Select(x => x.Path).Where(File.Exists).ToList();
        ledger.AddScrapFiles(images.Take(2), poses);
        ledger.AddScrapFiles(images.Skip(2));
        ledger.AddScrapText("What if the Hollow King was the first Ember Knight?", ideas);
        ledger.AddScrapText("Sera hums the lullaby her mother sang: the only time the flames go quiet.", ideas);
    }

    /// <summary>Demo prompt snippets: sections, names, {{variables}} and uses (once).</summary>
    static void SeedPromptSnippets(Ledger ledger)
    {
        if (ledger.CountScraps(ScrapPiles.Prompts) > 0) return;
        var styles = ledger.AddScrapSection("Styles", ScrapPiles.Prompts);
        var lighting = ledger.AddScrapSection("Lighting", ScrapPiles.Prompts);
        var negatives = ledger.AddScrapSection("Negatives", ScrapPiles.Prompts);
        void Add(string text, string section = "", string? name = null, int uses = 0)
        {
            var s = ledger.AddScrapText(text, section, ScrapPiles.Prompts, name);
            for (int i = 0; i < uses; i++) ledger.MarkScrapUsed(s.Id);
        }
        Add("masterpiece, best quality, highly detailed, sharp focus", uses: 14);
        Add("full body turnaround, front, side and back views, neutral A-pose, plain light grey background", name: "Turnaround sheet", uses: 6);
        Add("loose ink linework, flat cel shading, muted earth palette, visible paper grain", styles, "Ink and cel", uses: 3);
        Add("painterly concept art, broad brush strokes, atmospheric perspective, {{palette}} colour palette", styles, "Painterly concept", uses: 9);
        Add("golden hour rim light, long soft shadows, warm bounce light from the ground", lighting, uses: 4);
        Add("volumetric fog, cold moonlight through {{window}}, deep blue shadows, a single warm lantern", lighting, "Moonlit interior", uses: 1);
        Add("blurry, lowres, extra fingers, deformed hands, watermark, signature, text, jpeg artifacts, oversaturated", negatives, "Standard negatives", uses: 21);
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
