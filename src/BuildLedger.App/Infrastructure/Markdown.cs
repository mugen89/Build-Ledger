using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BuildLedger.Core.Text;

namespace BuildLedger.App.Infrastructure;

/// <summary>Callbacks used while rendering markdown.</summary>
public sealed class MarkdownContext
{
    /// <summary>Returns true when a [[link]] target resolves to an entry.</summary>
    public Func<string, bool> LinkExists { get; init; } = _ => false;
    public Action<string> OpenLink { get; init; } = _ => { };
    /// <summary>Resolves ![[embed]] / ![](path) to a local image path.</summary>
    public Func<string, string?> ResolveImage { get; init; } = _ => null;
}

/// <summary>
/// A small markdown → FlowDocument renderer: headings, emphasis, lists, task lists, quotes, code,
/// tables, rules, images and [[wiki links]]. All colors are theme resources so it re-themes live.
/// </summary>
public static partial class MarkdownRenderer
{
    [GeneratedRegex(@"(?<code>`[^`\r\n]+`)|(?<wiki>!?\[\[[^\[\]\r\n]+?\]\])|(?<link>\[(?<lt>[^\]\r\n]+)\]\((?<lu>[^)\s]+)\))|(?<bold>\*\*(?<bt>.+?)\*\*)|(?<strike>~~(?<st>.+?)~~)|(?<ital>(?<![\w*])\*(?<it>[^*\s](?:[^*]*?[^*\s])?)\*(?![\w*]))|(?<url>https?://[^\s<>()\[\]]+)|(?<tag>(?<![\w&#])#[A-Za-z][\w\-/]*)")]
    private static partial Regex InlineRx();

    [GeneratedRegex(@"^(?<indent>\s*)(?<marker>[-*+]|\d+[.)])\s+(?<task>\[[ xX]\]\s+)?(?<text>.*)$")]
    private static partial Regex ListRx();

    [GeneratedRegex(@"^!\[\[(?<t>[^\]]+)\]\]$|^!\[[^\]]*\]\((?<u>[^)\s]+)\)$")]
    private static partial Regex ImageLineRx();

    public static FlowDocument Render(string? markdown, MarkdownContext ctx)
    {
        var doc = new FlowDocument { PagePadding = new Thickness(0), TextAlignment = TextAlignment.Left };
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "F.Editor");
        doc.SetResourceReference(FlowDocument.FontSizeProperty, "S.EditorFontSize");
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "B.Text");
        doc.LineHeight = double.NaN;

        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        int i = 0;
        var para = new List<string>();

        void FlushParagraph()
        {
            if (para.Count == 0) return;
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
            for (int k = 0; k < para.Count; k++)
            {
                AddInlines(p.Inlines, para[k], ctx);
                if (k < para.Count - 1) p.Inlines.Add(new LineBreak());
            }
            doc.Blocks.Add(p);
            para.Clear();
        }

        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0) { FlushParagraph(); i++; continue; }

            // a comment line (a note's marker, the vault file's footer) is not shown, as in other Markdown viewers
            if (trimmed.StartsWith("<!--", StringComparison.Ordinal) && trimmed.EndsWith("-->", StringComparison.Ordinal))
            {
                FlushParagraph();
                i++;
                continue;
            }

            // fenced code
            if (trimmed.StartsWith("```"))
            {
                FlushParagraph();
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("```")) code.Add(lines[i++]);
                i++;
                var p = new Paragraph(new Run(string.Join("\n", code))) { Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 2, 0, 12) };
                p.SetResourceReference(Block.BackgroundProperty, "B.Control");
                p.SetResourceReference(TextElement.FontFamilyProperty, "F.Mono");
                p.FontSize = 12.5;
                doc.Blocks.Add(p);
                continue;
            }

            // heading
            if (trimmed.StartsWith('#'))
            {
                int level = trimmed.TakeWhile(c => c == '#').Count();
                if (level <= 6 && trimmed.Length > level && trimmed[level] == ' ')
                {
                    FlushParagraph();
                    var p = new Paragraph
                    {
                        FontWeight = FontWeights.SemiBold,
                        FontSize = level switch { 1 => 24, 2 => 20, 3 => 17, 4 => 15.5, _ => 14 },
                        Margin = new Thickness(0, level <= 2 ? 14 : 10, 0, 6),
                    };
                    p.SetResourceReference(TextElement.FontFamilyProperty, "F.Display");
                    AddInlines(p.Inlines, trimmed[(level + 1)..], ctx);
                    doc.Blocks.Add(p);
                    i++;
                    continue;
                }
            }

            // horizontal rule
            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                var rule = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
                rule.SetResourceReference(Border.BackgroundProperty, "B.Border");
                doc.Blocks.Add(new BlockUIContainer(rule));
                i++;
                continue;
            }

            // standalone image
            var im = ImageLineRx().Match(trimmed);
            if (im.Success)
            {
                FlushParagraph();
                var target = im.Groups["t"].Success ? im.Groups["t"].Value.Split('|')[0] : Uri.UnescapeDataString(im.Groups["u"].Value);
                var path = ctx.ResolveImage(target);
                if (path != null)
                {
                    var img = new Image { MaxHeight = 460, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Cursor = System.Windows.Input.Cursors.Hand };
                    Img.SetSize(img, 1200);
                    Img.SetPath(img, path);
                    img.ToolTip = target;
                    doc.Blocks.Add(new BlockUIContainer(img) { Margin = new Thickness(0, 4, 0, 12) });
                }
                else
                {
                    var p = new Paragraph(new Run($"🖼 {target} (not found)")) { Margin = new Thickness(0, 0, 0, 10) };
                    p.SetResourceReference(TextElement.ForegroundProperty, "B.TextFaint");
                    doc.Blocks.Add(p);
                }
                i++;
                continue;
            }

            // quote
            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                var quote = new Section { Padding = new Thickness(14, 2, 0, 2), Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(3, 0, 0, 0) };
                quote.SetResourceReference(Block.BorderBrushProperty, "B.Accent");
                quote.SetResourceReference(TextElement.ForegroundProperty, "B.TextMuted");
                while (i < lines.Length && lines[i].Trim().StartsWith('>'))
                {
                    var q = lines[i].Trim()[1..].TrimStart();
                    var p = new Paragraph { Margin = new Thickness(0, 2, 0, 2) };
                    AddInlines(p.Inlines, q, ctx);
                    quote.Blocks.Add(p);
                    i++;
                }
                doc.Blocks.Add(quote);
                continue;
            }

            // table
            if (trimmed.StartsWith('|') && i + 1 < lines.Length && lines[i + 1].Trim().StartsWith('|') && lines[i + 1].Contains("--"))
            {
                FlushParagraph();
                var rows = new List<string[]>();
                while (i < lines.Length && lines[i].Trim().StartsWith('|'))
                {
                    var cells = lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                    if (!cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':' or ' '))) rows.Add(cells);
                    i++;
                }
                doc.Blocks.Add(BuildTable(rows, ctx));
                continue;
            }

            // lists
            var lm = ListRx().Match(line);
            if (lm.Success)
            {
                FlushParagraph();
                var container = new Section { Margin = new Thickness(0, 0, 0, 10) };
                while (i < lines.Length && ListRx().Match(lines[i]) is { Success: true } m)
                {
                    int indent = m.Groups["indent"].Value.Replace("\t", "    ").Length / 2;
                    bool ordered = char.IsDigit(m.Groups["marker"].Value[0]);
                    var p = new Paragraph { Margin = new Thickness(6 + indent * 20, 1, 0, 1), TextIndent = 0 };
                    if (m.Groups["task"].Success)
                    {
                        bool done = m.Groups["task"].Value.Contains('x', StringComparison.OrdinalIgnoreCase);
                        var box = new Run(done ? " " : " ");
                        box.SetResourceReference(TextElement.FontFamilyProperty, "F.Icons");
                        box.SetResourceReference(TextElement.ForegroundProperty, done ? "B.Accent" : "B.TextMuted");
                        p.Inlines.Add(box);
                        if (done)
                        {
                            var span = new Span { TextDecorations = TextDecorations.Strikethrough };
                            span.SetResourceReference(TextElement.ForegroundProperty, "B.TextMuted");
                            AddInlines(span.Inlines, m.Groups["text"].Value, ctx);
                            p.Inlines.Add(span);
                        }
                        else AddInlines(p.Inlines, m.Groups["text"].Value, ctx);
                    }
                    else
                    {
                        var marker = new Run(ordered ? m.Groups["marker"].Value.TrimEnd(')', '.') + ".  " : (indent % 2 == 0 ? "•  " : "◦  "));
                        marker.SetResourceReference(TextElement.ForegroundProperty, "B.Accent");
                        p.Inlines.Add(marker);
                        AddInlines(p.Inlines, m.Groups["text"].Value, ctx);
                    }
                    container.Blocks.Add(p);
                    i++;
                }
                doc.Blocks.Add(container);
                continue;
            }

            para.Add(line.TrimEnd());
            i++;
        }
        FlushParagraph();
        return doc;
    }

    static Table BuildTable(List<string[]> rows, MarkdownContext ctx)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 12), BorderThickness = new Thickness(1) };
        table.SetResourceReference(Table.BorderBrushProperty, "B.Border");
        int cols = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
        for (int c = 0; c < cols; c++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        for (int r = 0; r < rows.Count; r++)
        {
            var row = new TableRow();
            if (r == 0) row.SetResourceReference(TableRow.BackgroundProperty, "B.Control");
            for (int c = 0; c < cols; c++)
            {
                var p = new Paragraph { Margin = new Thickness(0) };
                if (r == 0) p.FontWeight = FontWeights.SemiBold;
                AddInlines(p.Inlines, c < rows[r].Length ? rows[r][c] : "", ctx);
                var cell = new TableCell(p) { Padding = new Thickness(9, 5, 9, 5), BorderThickness = new Thickness(0, 0, 1, 1) };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "B.Border");
                row.Cells.Add(cell);
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    /// <summary>Parses inline markdown into WPF inlines.</summary>
    public static void AddInlines(InlineCollection target, string text, MarkdownContext ctx)
    {
        int pos = 0;
        foreach (Match m in InlineRx().Matches(text))
        {
            if (m.Index > pos) target.Add(new Run(text[pos..m.Index]));
            pos = m.Index + m.Length;

            if (m.Groups["code"].Success)
            {
                var run = new Run(m.Value[1..^1]) { FontSize = 12.5 };
                run.SetResourceReference(TextElement.FontFamilyProperty, "F.Mono");
                run.SetResourceReference(TextElement.BackgroundProperty, "B.Control");
                run.SetResourceReference(TextElement.ForegroundProperty, "B.Accent");
                target.Add(run);
            }
            else if (m.Groups["wiki"].Success)
            {
                var parsed = WikiLinks.Parse(m.Value);
                if (parsed.Count == 0) { target.Add(new Run(m.Value)); continue; }
                var link = parsed[0];
                if (link.IsEmbed && ctx.ResolveImage(link.Target) is { } imgPath)
                {
                    var img = new Image { MaxHeight = 160, Stretch = Stretch.Uniform };
                    Img.SetSize(img, 480);
                    Img.SetPath(img, imgPath);
                    target.Add(new InlineUIContainer(img) { BaselineAlignment = BaselineAlignment.Bottom });
                    continue;
                }
                bool exists = ctx.LinkExists(link.Target);
                var h = new Hyperlink(new Run(link.Display)) { Cursor = System.Windows.Input.Cursors.Hand, TextDecorations = null };
                h.SetResourceReference(TextElement.ForegroundProperty, exists ? "B.Link" : "B.TextFaint");
                if (!exists)
                {
                    h.TextDecorations = new TextDecorationCollection
                    {
                        new TextDecoration(TextDecorationLocation.Underline, new Pen(Brushes.Gray, 1) { DashStyle = DashStyles.Dot }, 2,
                            TextDecorationUnit.FontRecommended, TextDecorationUnit.FontRecommended),
                    };
                }
                h.ToolTip = exists ? $"Open “{link.Target}”" : $"“{link.Target}” doesn’t exist yet — click to create it";
                var target0 = link.Target;
                h.Click += (_, _) => ctx.OpenLink(target0);
                target.Add(h);
            }
            else if (m.Groups["link"].Success)
            {
                var url = m.Groups["lu"].Value;
                var h = new Hyperlink(new Run(m.Groups["lt"].Value)) { Cursor = System.Windows.Input.Cursors.Hand };
                h.SetResourceReference(TextElement.ForegroundProperty, "B.Link");
                h.ToolTip = url;
                h.Click += (_, _) => BuildLedger.App.Services.Shell.OpenUrl(url);
                target.Add(h);
            }
            else if (m.Groups["url"].Success)
            {
                var url = m.Value.TrimEnd('.', ',', ';', ':');
                var h = new Hyperlink(new Run(url)) { Cursor = System.Windows.Input.Cursors.Hand };
                h.SetResourceReference(TextElement.ForegroundProperty, "B.Link");
                h.Click += (_, _) => BuildLedger.App.Services.Shell.OpenUrl(url);
                target.Add(h);
                if (url.Length < m.Value.Length) target.Add(new Run(m.Value[url.Length..]));
            }
            else if (m.Groups["bold"].Success)
            {
                var b = new Bold();
                AddInlines(b.Inlines, m.Groups["bt"].Value, ctx);
                target.Add(b);
            }
            else if (m.Groups["strike"].Success)
            {
                var s = new Span { TextDecorations = TextDecorations.Strikethrough };
                s.SetResourceReference(TextElement.ForegroundProperty, "B.TextMuted");
                AddInlines(s.Inlines, m.Groups["st"].Value, ctx);
                target.Add(s);
            }
            else if (m.Groups["ital"].Success)
            {
                var it = new Italic();
                AddInlines(it.Inlines, m.Groups["it"].Value, ctx);
                target.Add(it);
            }
            else if (m.Groups["tag"].Success)
            {
                var run = new Run(m.Value);
                run.SetResourceReference(TextElement.ForegroundProperty, "B.Accent");
                target.Add(run);
            }
        }
        if (pos < text.Length) target.Add(new Run(text[pos..]));
    }
}

/// <summary>Read-only markdown viewer: bind <c>Markdown</c> and <c>Context</c>.</summary>
public sealed class MarkdownView : FlowDocumentScrollViewer
{
    public static readonly DependencyProperty MarkdownProperty =
        DependencyProperty.Register(nameof(Markdown), typeof(string), typeof(MarkdownView), new PropertyMetadata(null, (d, _) => ((MarkdownView)d).Rebuild()));

    public static readonly DependencyProperty ContextProperty =
        DependencyProperty.Register(nameof(Context), typeof(MarkdownContext), typeof(MarkdownView), new PropertyMetadata(null, (d, _) => ((MarkdownView)d).Rebuild()));

    public string? Markdown { get => (string?)GetValue(MarkdownProperty); set => SetValue(MarkdownProperty, value); }
    public MarkdownContext? Context { get => (MarkdownContext?)GetValue(ContextProperty); set => SetValue(ContextProperty, value); }

    public MarkdownView()
    {
        IsToolBarVisible = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = true;
        SetResourceReference(SelectionBrushProperty, "B.Accent");
        SelectionOpacity = 0.35;
    }

    System.Windows.Threading.DispatcherTimer? _timer;

    void Rebuild()
    {
        // Debounce: live preview while typing.
        if (_timer == null)
        {
            _timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(180),
            };
            _timer.Tick += (_, _) =>
            {
                _timer.Stop();
                Document = MarkdownRenderer.Render(Markdown, Context ?? new MarkdownContext());
            };
        }
        if (Document == null)
        {
            Document = MarkdownRenderer.Render(Markdown, Context ?? new MarkdownContext());
            return;
        }
        _timer.Stop();
        _timer.Start();
    }
}
