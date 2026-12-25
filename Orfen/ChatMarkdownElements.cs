using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Binding = System.Windows.Data.Binding;
using Clipboard = System.Windows.Clipboard;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TextBox = System.Windows.Controls.TextBox;
using RichTextBox = System.Windows.Controls.RichTextBox;
using Button = System.Windows.Controls.Button;

namespace Orfen;

internal static class ChatMarkdownElements
{
    internal sealed class CodeState(System.Text.StringBuilder content, System.Windows.Controls.Primitives.TextBoxBase text)
    {
        internal void Append(string delta)
        {
            content.Append(delta);
            text.AppendText(delta);
        }
    }

    internal static Brush ColorBrush(string key) => System.Windows.Application.Current?.TryFindResource(key) as Brush
        ?? new SolidColorBrush(key switch
        {
            "SurfaceBrush18181F" => Color.FromRgb(24, 24, 31),
            "SurfaceBrush1A1A22" => Color.FromRgb(26, 26, 34),
            "SurfaceBrush21212A" => Color.FromRgb(33, 33, 42),
            "BorderBrush383643" => Color.FromRgb(56, 54, 67),
            "TextBrush9EA8AC" => Color.FromRgb(158, 168, 172),
            "TextBrush7E8B90" => Color.FromRgb(126, 139, 144),
            "SyntaxKeywordBrush" => Color.FromRgb(167, 157, 208),
            "SyntaxStringBrush" => Color.FromRgb(157, 187, 153),
            "SyntaxNumberBrush" => Color.FromRgb(204, 169, 133),
            "SyntaxCommentBrush" => Color.FromRgb(126, 145, 137),
            "SyntaxTypeBrush" => Color.FromRgb(127, 183, 194),
            "SyntaxTagBrush" => Color.FromRgb(180, 161, 197),
            "NeutralLinkBrush" => Color.FromRgb(200, 200, 200),
            _ => Color.FromRgb(200, 200, 200)
        });

    static void Constrain(FrameworkElement element, FrameworkElement? host)
    {
        if (host == null) element.MaxWidth = 600;
        else BindingOperations.SetBinding(element, FrameworkElement.MaxWidthProperty,
            new Binding(nameof(FrameworkElement.MaxWidth)) { Source = host, FallbackValue = 600d });
    }

    static Thickness CodeInkMargin(double scrollbar=0)=>new(UiLayout.Chat.Gap,UiLayout.Chat.Small,
        UiLayout.Chat.Gap,UiLayout.Chat.Small+scrollbar);

    internal static Block Code(string code, string? language, FrameworkElement? host, bool highlight = true)
    {
        var content = new System.Text.StringBuilder(code);
        // A fenced block's final line ending otherwise creates an extra blank
        // TextBox line. Keep it in content for exact copying and streaming.
        string displayCode=highlight && code.EndsWith("\r\n",StringComparison.Ordinal)?code[..^2]:
            highlight && code.EndsWith('\n')?code[..^1]:code;
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(UiLayout.Chat.Gap, UiLayout.Chat.Small, UiLayout.Chat.Gap, 0) };
        if (!string.IsNullOrWhiteSpace(language))
            header.Children.Add(new TextBlock
            {
                Text = language, Foreground = ColorBrush("TextBrush7E8B90"),
                FontSize = UiTypography.Technical, VerticalAlignment = VerticalAlignment.Center
            });
        var copy = new Button
        {
            Content = AppText.Pick("Копировать", "Copy"),
            Style = System.Windows.Application.Current?.TryFindResource("ChatCopyButtonStyle") as Style,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        DockPanel.SetDock(copy, Dock.Right);
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(content.ToString()); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or ArgumentException)
            { copy.ToolTip = AppText.Pick("Буфер обмена недоступен", "Clipboard unavailable"); }
        };
        var footer=new DockPanel{LastChildFill=false,Margin=new Thickness(UiLayout.Chat.Gap,0,UiLayout.Chat.Gap,UiLayout.Chat.Gap)};
        footer.Children.Add(copy);
        panel.Children.Add(header);
        var text = new TextBox
        {
            Text = displayCode, IsReadOnly = true, IsUndoEnabled = false, AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"),
            FontSize = UiTypography.Body, Foreground = ColorBrush("TextBrushC8C8C8"),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(UiLayout.Chat.Gap, UiLayout.Chat.Small, UiLayout.Chat.Gap, UiLayout.Chat.Small),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        FrameworkElement presentation = highlight && code.Length <= 150_000 &&
            ChatCodeHighlighter.LanguageId(language) != null ? new CodeLayers(text, displayCode, language!) : text;
        Grid.SetRow(presentation, 1); panel.Children.Add(presentation);
        Grid.SetRow(footer,2);panel.Children.Add(footer);
        var box = new Border
        {
            Background = ColorBrush("SurfaceBrush18181F"), CornerRadius = UiLayout.Chat.BlockCorners, Child = panel,
            Tag = new CodeState(content,text)
        };
        Constrain(box, host);
        return new BlockUIContainer(box) { Margin = new Thickness(0, UiLayout.Chat.Small, 0, UiLayout.Chat.Gap) };
    }

    static readonly System.Collections.Generic.Dictionary<CodeTokenKind, Brush> TokenBrushes =
        Enum.GetValues<CodeTokenKind>().ToDictionary(kind => kind, CreateTokenBrush);

    static Brush TokenBrush(CodeTokenKind kind) => TokenBrushes[kind];

    static Brush CreateTokenBrush(CodeTokenKind kind)
    {
        var key = kind switch
        {
            CodeTokenKind.Keyword => "SyntaxKeywordBrush",
            CodeTokenKind.String => "SyntaxStringBrush",
            CodeTokenKind.Number => "SyntaxNumberBrush",
            CodeTokenKind.Comment => "SyntaxCommentBrush",
            CodeTokenKind.Type => "SyntaxTypeBrush",
            CodeTokenKind.Tag => "SyntaxTagBrush",
            _ => "NeutralTextBrush"
        };
        var source=ColorBrush(key) as SolidColorBrush;
        var brush = new SolidColorBrush(source?.Color??Color.FromRgb(200,200,200));
        brush.Freeze();
        return brush;
    }

    // Defer grammar loading and drawing for off-screen blocks in long chats.
    // The TextBox stays usable while waiting and owns all text interaction.
    sealed class CodeLayers : Grid
    {
        readonly TextBox text;
        readonly string code, language;
        FrameworkElement? root;
        bool queued, finished;
        public CodeLayers(TextBox text, string code, string language)
        {
            this.text=text; this.code=code; this.language=language;
            Children.Add(text);
            Loaded+=(_,_)=>Attach();
            Unloaded+=(_,_)=>Detach();
        }
        void Attach()
        {
            if(finished)return;
            root=PresentationSource.FromVisual(this)?.RootVisual as FrameworkElement;
            if(root!=null)
            {
                root.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(Scrolled),true);
                root.SizeChanged+=Resized;
            }
            Queue();
        }
        void Detach()
        {
            if(root==null)return;
            root.RemoveHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler(Scrolled));
            root.SizeChanged-=Resized;root=null;
        }
        void Scrolled(object sender,ScrollChangedEventArgs e)
        {
            if(e.OriginalSource is ScrollViewer scroll && scroll.IsAncestorOf(this))Queue();
        }
        void Resized(object sender,SizeChangedEventArgs e)=>Queue();
        void Queue()
        {
            if(queued||finished)return;
            queued=true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>
            {
                queued=false;
                if(!IsLoaded || finished || !InViewport())return;
                finished=true;Detach();
                var tokens=ChatCodeHighlighter.Highlight(code,language);
                var colored=tokens.Length>0?CodeInk.Create(code,language,tokens,text):null;
                if(colored==null)return;
                text.Foreground=Brushes.Transparent;
                text.SelectionTextBrush=ColorBrush("TextBrushC8C8C8");
                var canvas=new Canvas{ClipToBounds=true,IsHitTestVisible=false,Margin=CodeInkMargin()};
                var shift=new TranslateTransform();
                colored.RenderTransform=shift;canvas.Children.Add(colored);Children.Add(canvas);
                text.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>
                {
                    shift.X=-e.HorizontalOffset;
                    canvas.Margin=CodeInkMargin(e.ExtentWidth>e.ViewportWidth?SystemParameters.HorizontalScrollBarHeight:0);
                }));
            }));
        }
        bool InViewport()
        {
            if(!IsVisible || ActualWidth<=0 || ActualHeight<=0)return false;
            try
            {
                for(DependencyObject? parent=VisualTreeHelper.GetParent(this);parent!=null;parent=VisualTreeHelper.GetParent(parent))
                {
                    if(parent is FrameworkElement element && (element==root || element is ScrollViewer || element.ClipToBounds))
                    {
                        var bounds=TransformToAncestor(element).TransformBounds(new Rect(RenderSize));
                        if(!bounds.IntersectsWith(new Rect(element.RenderSize)))return false;
                    }
                    if(parent==root)break;
                }
                return true;
            }
            catch(InvalidOperationException){return false;}
        }
    }

    // Frozen drawings can be reused by identical completed blocks. TextBox
    // remains the input surface, including selection and horizontal scrolling.
    sealed class CodeInk : FrameworkElement
    {
        static readonly Dictionary<(string Code, string Language, double Dpi), DrawingGroup> Drawings = new();
        static readonly Queue<(string Code, string Language, double Dpi)> Order = new();
        static int chars;
        readonly DrawingGroup drawing;
        CodeInk(DrawingGroup drawing)
        {
            this.drawing = drawing;
            IsHitTestVisible = false;
            Width = Math.Max(1, drawing.Bounds.Right + 2);
            Height = Math.Max(1, drawing.Bounds.Bottom + 2);
        }
        protected override void OnRender(DrawingContext context) => context.DrawDrawing(drawing);

        internal static CodeInk? Create(string code, string language, CodeToken[] tokens, Visual host)
        {
            try
            {
                double dpi = VisualTreeHelper.GetDpi(host).PixelsPerDip;
                var key = (code, language, dpi);
                if (!Drawings.TryGetValue(key, out var drawing))
                {
                    var formatted = new FormattedText(code, System.Globalization.CultureInfo.InvariantCulture,
                        System.Windows.FlowDirection.LeftToRight, new Typeface("Consolas"), UiTypography.Body,
                        ColorBrush("TextBrushC8C8C8"), dpi);
                    foreach (var token in tokens)
                        formatted.SetForegroundBrush(TokenBrush(token.Kind), token.Start, token.Length);
                    drawing = new DrawingGroup();
                    using (var context = drawing.Open()) context.DrawText(formatted, new System.Windows.Point(0, 0));
                    drawing.Freeze();
                    while (Order.Count > 0 && (Order.Count >= 32 || chars + code.Length > 250_000))
                    {
                        var old = Order.Dequeue();
                        if (Drawings.Remove(old)) chars -= old.Code.Length;
                    }
                    Drawings[key] = drawing; Order.Enqueue(key); chars += code.Length;
                }
                return new CodeInk(drawing);
            }
            catch (Exception) { return null; }
        }
    }

    internal static Block Table(Markdig.Extensions.Tables.Table table, string source, FrameworkElement? host)
    {
        var grid = new Grid { SnapsToDevicePixels=true, UseLayoutRounding=true };
        var rows = table.OfType<Markdig.Extensions.Tables.TableRow>().ToArray();
        int columns = rows.Select(r => r.OfType<Markdig.Extensions.Tables.TableCell>().Count()).DefaultIfEmpty(0).Max();
        for (int i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(180) });
        for (int r = 0; r < rows.Length; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // Paint each row as one surface so adjacent cells cannot leave vertical seams.
            var rowSurface=new Border
            {
                Background=ColorBrush(rows[r].IsHeader?"SurfaceBrush21212A":r%2==0?"SurfaceBrush18181F":"SurfaceBrush1A1A22"),
                BorderBrush=ColorBrush("BorderBrush383643"),BorderThickness=new Thickness(0,0,0,rows[r].IsHeader?1:0),
                IsHitTestVisible=false
            };
            Grid.SetRow(rowSurface,r);Grid.SetColumnSpan(rowSurface,Math.Max(1,columns));grid.Children.Add(rowSurface);
            int c = 0;
            foreach (var cell in rows[r].OfType<Markdig.Extensions.Tables.TableCell>())
            {
                if (c >= columns) break;
                var text = new TextBlock
                {
                    FontFamily=(host as System.Windows.Controls.Control)?.FontFamily??new FontFamily("Segoe UI"),
                    FontSize=UiTypography.AuxiliaryTitle, Foreground=ColorBrush("TextBrushC8C8C8"),
                    TextWrapping=TextWrapping.Wrap, LineHeight=UiLayout.Chat.LineHeight,
                    FontWeight = rows[r].IsHeader ? FontWeights.SemiBold : FontWeights.Normal,
                    TextAlignment = c < table.ColumnDefinitions.Count ? table.ColumnDefinitions[c].Alignment switch
                    {
                        Markdig.Extensions.Tables.TableColumnAlign.Center => TextAlignment.Center,
                        Markdig.Extensions.Tables.TableColumnAlign.Right => TextAlignment.Right,
                        _ => TextAlignment.Left
                    } : TextAlignment.Left
                };
                foreach (var block in cell)
                {
                    if (text.Inlines.Count > 0) text.Inlines.Add(new LineBreak());
                    if (block is Markdig.Syntax.ParagraphBlock p)
                        ChatMarkdownRenderer.AddInlines(text.Inlines, p.Inline, source);
                    else text.Inlines.Add(new Run(ChatMarkdownRenderer.Slice(block, source)));
                }
                var border = new Border
                {
                    Padding=new Thickness(UiLayout.Chat.Gap,UiLayout.Chat.Small,UiLayout.Chat.Gap,UiLayout.Chat.Small),
                    Child = text
                };
                EnableCellSelection(border,text);
                Grid.SetRow(border, r); Grid.SetColumn(border, c++); grid.Children.Add(border);
            }
        }
        var scroller = new ScrollViewer
        {
            Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Constrain(scroller, host);
        return new BlockUIContainer(scroller) { Margin = new Thickness(0, UiLayout.Chat.Small, 0, UiLayout.Chat.Gap) };
    }

    // Keep large tables lightweight. A read-only editor exists only while a cell
    // is being selected; hyperlinks remain directly clickable in the normal view.
    static void EnableCellSelection(Border container,TextBlock text)
    {
        container.PreviewMouseLeftButtonDown+=(_,e)=>
        {
            if(container.Child!=text)return;
            for(DependencyObject? node=e.OriginalSource as DependencyObject;node!=null&&node!=text;)
            {
                if(node is Hyperlink)return;
                node=node is FrameworkContentElement content?content.Parent:
                    node is Visual?VisualTreeHelper.GetParent(node):null;
            }
            var point=e.GetPosition(text);
            var paragraph=new Paragraph{Margin=new Thickness(0),TextAlignment=text.TextAlignment,FontWeight=text.FontWeight};
            while(text.Inlines.FirstInline is { } inline){text.Inlines.Remove(inline);paragraph.Inlines.Add(inline);}
            var document=new FlowDocument(paragraph){FontFamily=text.FontFamily,FontSize=text.FontSize,Foreground=text.Foreground,
                PagePadding=new Thickness(0),LineHeight=UiLayout.Chat.LineHeight,ColumnWidth=double.PositiveInfinity};
            var editor=new RichTextBox(document){Style=System.Windows.Application.Current?.TryFindResource("ChatTableCellTextStyle") as Style,
                IsReadOnly=true,IsUndoEnabled=false,IsDocumentEnabled=true,BorderThickness=new Thickness(0),Padding=new Thickness(0),
                Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            container.Child=editor;editor.UpdateLayout();editor.Focus();
            var anchor=editor.GetPositionFromPoint(point,true);
            if(anchor!=null)
            {
                editor.Selection.Select(anchor,anchor);editor.CaptureMouse();
                editor.PreviewMouseMove+=(_,move)=>
                {
                    if(move.LeftButton==System.Windows.Input.MouseButtonState.Pressed && editor.GetPositionFromPoint(move.GetPosition(editor),true) is { } end)
                        editor.Selection.Select(anchor,end);
                };
                editor.PreviewMouseLeftButtonUp+=(_,_)=>{if(editor.IsMouseCaptured)editor.ReleaseMouseCapture();};
            }
            editor.LostKeyboardFocus+=(_,_)=>editor.Dispatcher.BeginInvoke(new Action(()=>
            {
                if(editor.IsKeyboardFocusWithin||container.Child!=editor)return;
                var source=editor.Document.Blocks.FirstBlock as Paragraph;
                if(source!=null)while(source.Inlines.FirstInline is { } inline){source.Inlines.Remove(inline);text.Inlines.Add(inline);}
                container.Child=text;
            }),System.Windows.Threading.DispatcherPriority.Background);
            e.Handled=true;
        };
    }

    internal static Hyperlink Link(string url, ChatLinkTarget target)
    {
        var link = new Hyperlink
        {
            Foreground = ColorBrush("NeutralLinkBrush"),
            ToolTip = target.Destination, TextDecorations = TextDecorations.Underline
        };
        link.Click += (_, _) => ChatLinkPolicy.Open(target);
        return link;
    }
}
