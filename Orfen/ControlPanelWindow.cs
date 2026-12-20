using System.Windows;
using System.Windows.Controls;
using System.IO;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TabControl = System.Windows.Controls.TabControl;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;
using ComboBox = System.Windows.Controls.ComboBox;

namespace Orfen;

internal sealed record ModelPanelInfo(
    string Name, string Source, string Architecture, string Quantization, string FileSize,
    string Connection, string Identifier, string Protocol, string ApiKey,
    string MaximumContext, string ActiveContext, string SystemRole, string Tools, string Reasoning)
{
    static string Unknown => AppText.Pick("Не определено", "Unknown");
    static string NotApplicable => AppText.Pick("Не применимо", "Not applicable");
    static string Support(bool? value) => value switch
    {
        true => AppText.Pick("Поддерживается", "Supported"),
        false => AppText.Pick("Не поддерживается", "Not supported"),
        _ => Unknown
    };

    internal static ModelPanelInfo Read(bool local, string? selection, bool loaded, HybridModelEngine engine)
    {
        string name = string.IsNullOrWhiteSpace(selection) ? Unknown : selection;
        string architecture = Unknown, quantization = local ? Unknown : NotApplicable;
        string size = local ? Unknown : NotApplicable, maximum = Unknown;
        string active = Unknown, system = Unknown, tools = Unknown, reasoning = Unknown;
        if (local && !string.IsNullOrWhiteSpace(selection))
        {
            try
            {
                var files = GgufModelFiles.Resolve(selection);
                var identity = ModelIdentity.FromPath(files.FirstPath);
                name = identity.Name;
                architecture = files.Architecture ?? Unknown;
                quantization = identity.Quantization is { } q
                    ? q + AppText.Pick(" (по имени файла)", " (from filename)") : Unknown;
                size = $"{files.TotalBytes / 1073741824d:F2} GiB";
                maximum = files.ContextLimit.ToString("N0");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
            {
                name = Path.GetFileNameWithoutExtension(selection);
            }
        }
        if (local && loaded)
        {
            active = engine.ContextSize.ToString("N0") + AppText.Pick(" (при загрузке)", " (loaded)");
            system = Support(engine.ReportedLocalSystemRole);
            tools = Support(engine.ReportedLocalTools);
            reasoning = Support(engine.ThinkingSupport switch
            {
                ThinkingSupport.Supported => true,
                ThinkingSupport.Unsupported => false,
                _ => null
            });
        }
        if (!local && !string.IsNullOrWhiteSpace(selection) && OpenAiApiEngine.SupportsReasoningEffort(selection))
            reasoning = AppText.Pick("Поддерживается (по правилу Orfen)", "Supported (Orfen rule)");
        if (!local && !string.IsNullOrWhiteSpace(selection))
        {
            var capabilities = OpenAiModelContextCatalog.Resolve(selection);
            if (capabilities.MaximumContext is int max) maximum = max.ToString("N0") + " · OpenAI";
            if (loaded) active = capabilities.WorkingContext.ToString("N0") +
                (capabilities.IsConfirmed ? AppText.Pick(" (каталог OpenAI)", " (OpenAI catalog)") :
                    AppText.Pick(" (оценка Orfen)", " (Orfen estimate)"));
        }

        string protocol = local ? "llama-server · Chat Completions" :
            string.IsNullOrWhiteSpace(selection) ? Unknown :
            OpenAiApiEngine.UsesResponses(selection) ? "Responses API" : "Chat Completions";
        string key = local ? NotApplicable :
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"))
                ? AppText.Pick("Отсутствует", "Missing") : AppText.Pick("Задан", "Present");
        return new(name, local ? "GGUF" : "OpenAI", architecture, quantization, size,
            loaded ? AppText.Pick("Подключено в Orfen", "Connected in Orfen") : AppText.Pick("Не подключено", "Not connected"),
            string.IsNullOrWhiteSpace(selection) ? Unknown : selection, protocol, key,
            maximum, active, system, tools, reasoning);
    }
}

internal sealed record ContextPanelInfo(string Maximum, string Configured, string Generation,
    string Source, bool HistoryEnabled, string HistoryDescription, string GlobalInstructions, string ChatInstructions);

internal sealed class ControlPanelWindow : Window
{
    internal int ApiWorkingContextLimit {get;private set;}=8192;
    internal int GgufWorkingContextLimit {get;private set;}=32768;
    TextBox? apiWorkLimitBox,ggufWorkLimitBox;
    internal bool LocalFullHistory {get;private set;}
    internal int HistoryTokenLimit {get;private set;}=8192;
    TextBox? historyLimitBox;
    CheckBox? fullHistoryCheck;
    internal string? RequestedEditor { get; private set; }
    internal AgentModuleSettings Modules { get; }
    internal bool InspectorEnabled { get; private set; }
    internal bool ApplyAgentSettings { get; private set; }
    internal AgentExecutionOptions ExecutionOptions { get; private set; }
    readonly AgentExecutionOptions executionOriginal;
    readonly Action refreshEnvironment;
    TextBox? iterationBox, secondsBox, preparationBox;
    TabItem? agentTab;
    internal ModelProfile? LoadProfile { get; private set; }
    internal bool LoadChanged => LoadProfile != null && loadOriginal != null &&
        (!LoadProfile.SameLoadSettings(loadOriginal) || LoadProfile.MemoryPolicy != loadOriginal.MemoryPolicy);
    internal bool ProfileChanged => LoadProfile != null && loadOriginal != null &&
        (LoadChanged || LoadProfile.Temperature != loadOriginal.Temperature || LoadProfile.TopP != loadOriginal.TopP ||
         LoadProfile.TopK != loadOriginal.TopK || LoadProfile.MinP != loadOriginal.MinP ||
         LoadProfile.RepeatPenalty != loadOriginal.RepeatPenalty || LoadProfile.FrequencyPenalty != loadOriginal.FrequencyPenalty ||
         LoadProfile.PresencePenalty != loadOriginal.PresencePenalty || LoadProfile.MaxTokens != loadOriginal.MaxTokens ||
         LoadProfile.Seed != loadOriginal.Seed || LoadProfile.ThinkingEnabled != loadOriginal.ThinkingEnabled ||
         !LoadProfile.StopSequences.SequenceEqual(loadOriginal.StopSequences));
    internal int CloudMaxTokens { get; private set; }
    internal bool CloudMaxChanged => CloudMaxTokens != initialCloudMaxTokens;
    readonly int initialCloudMaxTokens;
    internal string? CloudEffort { get; private set; }
    internal bool CloudEffortChanged => CloudEffort != initialCloudEffort;
    readonly string? initialCloudEffort;
    readonly ModelProfile? loadOriginal;
    readonly Dictionary<string, TextBox> generationFields = new();
    CheckBox? thinkingBox;
    ComboBox? effortBox;
    readonly Dictionary<string, TextBox> loadFields = new();
    ComboBox? contextMode, loadMode;
    TextBlock? loadError;
    internal string GlobalInstructions => globalInstructionsBox?.Text ?? "";
    internal string ChatInstructions => chatInstructionsBox?.Text ?? "";
    TextBox? globalInstructionsBox, chatInstructionsBox;
    internal bool RemoveMarkdown { get; private set; }
    internal bool RemoveEmoji { get; private set; }
    internal Action? SaveVoiceSettings { get; set; }
    readonly TabControl tabs = new() { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenTabControlStyle") };

    internal ControlPanelWindow(bool local, bool loaded, bool canEdit, bool canReason, ModelPanelInfo model,
        AgentModuleSettings modules, bool inspector, ResponseProcessingPreferences display, ModelProfile? loadProfile, ThinkingSupport thinkingSupport, string? cloudEffort, ContextPanelInfo contextInfo,
        AgentExecutionOptions executionOptions, Action refreshEnvironment, int cloudMaxTokens=0, bool cleanMode=false, bool developmentMode=false, bool localFullHistory=false, int historyTokenLimit=8192,
        int apiWorkingContextLimit=8192, int ggufWorkingContextLimit=32768)
    {
        Modules = new AgentModuleSettings
        {
            MemoryRead = modules.MemoryRead, MemoryWrite = modules.MemoryWrite,
            CommentActions = modules.CommentActions, InitialAnalysis = modules.InitialAnalysis,
            PeriodicAnalysis = modules.PeriodicAnalysis, AnalysisInterval = modules.AnalysisInterval,
            TaskObservation = modules.TaskObservation, ToolRecovery = modules.ToolRecovery,
            EvidenceObservation = modules.EvidenceObservation
        };
        ApiWorkingContextLimit=Math.Max(1,apiWorkingContextLimit);
        GgufWorkingContextLimit=Math.Max(1,ggufWorkingContextLimit);
        LocalFullHistory=localFullHistory;
        HistoryTokenLimit=Math.Max(1,historyTokenLimit);
        executionOriginal = ExecutionOptions = executionOptions;
        this.refreshEnvironment = refreshEnvironment;
        loadOriginal = loadProfile?.Copy();
        initialCloudEffort = CloudEffort = cloudEffort;
        initialCloudMaxTokens=CloudMaxTokens=cloudMaxTokens;
        InspectorEnabled = inspector;
        RemoveMarkdown = display.RemoveMarkdown;
        RemoveEmoji = display.RemoveEmoji;
        Title = AppText.Pick("Orfen — Настройки", "Orfen — Settings");
        Width = 960;
        Height = 720;
        MinWidth = 760;
        MinHeight = 560;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new DockPanel { Margin = UiLayout.AuxiliaryContentPadding };
        Content = root;
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = UiLayout.AuxiliarySectionTopSpacing
        };
        var close = new Button { Content = AppText.Pick("Закрыть", "Close"), Padding = UiLayout.ButtonPadding, MinHeight = UiLayout.ButtonHeight };
        close.Click += (_, _) => Close();
        footer.Children.Add(close);
        var save = new Button { Content = AppText.Pick("Применить", "Apply"), Padding = UiLayout.ButtonPadding,
            MinHeight = UiLayout.ButtonHeight, Margin = UiLayout.TrailingActionGap };
        save.Click += (_, _) => RequestAgentAction("save");
        footer.Children.Insert(0, save);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        loadError = new TextBlock { Foreground = OrfenPalette.Get("TextBrushD28E93"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        DockPanel.SetDock(loadError, Dock.Bottom);
        root.Children.Add(loadError);

        root.Children.Add(tabs);
        var pages = new[]
        {
            ("Модель", "Model"), ("Загрузка", "Loading"), ("Генерация", "Generation"),
            ("Контекст", "Context"), ("Память", "Memory"), ("Агент", "Agent"),
            ("Экспериментальные", "Experimental"), ("Отображение", "Display")
        };
        foreach (var (ru, en) in pages)
        {
            var body = new StackPanel { Margin = UiLayout.PanelPadding };
            if (ru == "Модель") AddModelBlocks(body, model);
            else if (ru == "Контекст") AddContextSettings(body, contextInfo, local);
            else if (ru == "Загрузка") AddLoadSettings(body);
            else if (ru == "Генерация") AddGenerationSettings(body, local, canReason, thinkingSupport);
            else if (ru == "Отображение")
            {
                var markdown = new CheckBox { Content = AppText.Pick("Убирать Markdown", "Strip Markdown"), IsChecked = RemoveMarkdown, Margin = UiLayout.SectionGapMargin };
                var emoji = new CheckBox { Content = AppText.Pick("Убирать эмодзи", "Strip emoji"), IsChecked = RemoveEmoji, Margin = UiLayout.SectionGapMargin };
                markdown.Checked += (_, _) => RemoveMarkdown = true;
                markdown.Unchecked += (_, _) => RemoveMarkdown = false;
                emoji.Checked += (_, _) => RemoveEmoji = true;
                emoji.Unchecked += (_, _) => RemoveEmoji = false;
                var displayGroup = new StackPanel();
                body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = displayGroup });
                displayGroup.Children.Add(markdown);
                displayGroup.Children.Add(emoji);
                displayGroup.Children.Add(new TextBlock { Text = AppText.Pick("Исходный ответ модели сохраняется без изменений.", "The raw model response is saved unchanged."), TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrush8C8C8C"), Margin = UiLayout.SectionTopMargin });
            }
            else if (ru is not ("Память" or "Агент" or "Экспериментальные"))
            {
                body.Children.Add(new TextBlock
                {
                    Text = AppText.Pick("Раздел настроек", "Settings section") + " · " + AppText.Pick(ru, en),
                    Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),
                    Margin = UiLayout.SectionGapMargin
                });
                body.Children.Add(new TextBlock
                {
                    Text = AppText.Pick("Поля этого раздела будут перенесены в панель на следующем этапе.", "Settings for this section will be moved into the panel in a later stage."),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = UiLayout.SectionGapMargin
                });
            }

            if (ru is "Память" or "Агент" or "Экспериментальные")
            {
                if(cleanMode || !developmentMode)
                    body.Children.Add(new TextBlock {
                        Text = cleanMode ? AppText.Pick("Чистый режим отключает агентские механизмы. Настройки можно подготовить заранее.", "Clean Mode disables agent mechanisms. Settings can be configured in advance.") :
                            AppText.Pick("Механизмы применяются в режиме разработки. Настройки можно изменить заранее.", "These mechanisms apply in development mode. Settings can be configured in advance."),
                        TextWrapping=TextWrapping.Wrap, Foreground=OrfenPalette.Get("TextBrushBEBEBE"), Margin=UiLayout.SectionGapMargin
                    });
                AddAgentSettings(body, ru);
            }

            var tab = new TabItem
            {
                Header = AppText.Pick(ru, en),
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenTabItemStyle"),
                Content = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = body
                }
            };
            tabs.Items.Add(tab);
            if (ru == "Агент") agentTab = tab;
        }
        tabs.SelectedIndex = 0;
        OrfenAuxiliaryTheme.Apply(this, true, settingsAppearance: true);
    }

    internal static (double Min,double Max,double Step) GenerationSliderRange(string key) => key switch
    {
        "temperature" => (0d, 2d, 0.05d),
        "topP" or "minP" => (0d, 1d, 0.01d),
        "repeat" => (0d, 2d, 0.01d),
        "frequency" or "presence" => (-2d, 2d, 0.1d),
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    };

    static void AttachIntegerStep(TextBox box, int step)
    {
        box.PreviewKeyDown += (_, e) =>
        {
            if(e.Key is not (System.Windows.Input.Key.Up or System.Windows.Input.Key.Down))return;
            if(!box.IsEnabled)return;
            string text=box.Text.Trim();
            if(string.Equals(text,"Auto",StringComparison.OrdinalIgnoreCase))text="0";
            if(!int.TryParse(text,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int value))return;
            long next=(long)value+(e.Key==System.Windows.Input.Key.Up?step:-step);
            if(next>=int.MinValue && next<=int.MaxValue)
                box.Text=next.ToString(System.Globalization.CultureInfo.InvariantCulture);
            e.Handled=true;
        };
    }

    // Shared layout for short settings. The editor remains the original control.
    internal static Grid SettingRow(string label, string? hint, FrameworkElement editor)
    {
        var row = new Grid { Margin = UiLayout.FieldMargin };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var caption = new StackPanel { Margin = UiLayout.HorizontalActionGap, VerticalAlignment = VerticalAlignment.Center };
        caption.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(hint))
            caption.Children.Add(new TextBlock { Text = hint, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle") });
        row.Children.Add(caption);
        editor.Width = 220;
        editor.Height = UiLayout.ComboBoxHeight;
        editor.VerticalAlignment = VerticalAlignment.Center;
        editor.Margin = new Thickness(0);
        Grid.SetColumn(editor, 1);
        row.Children.Add(editor);
        return row;
    }

    void AddContextSettings(StackPanel body, ContextPanelInfo info, bool local)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        StackPanel Section(string title)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title,
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
            return content;
        }
        void Hint(StackPanel parent, string text) => parent.Children.Add(new TextBlock
        {
            Text = text, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });
        void Row(StackPanel parent, string label, string value)
        {
            var row = new Grid { Margin = UiLayout.SectionGapMargin };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap,
                Foreground = OrfenPalette.Get("TextBrushBEBEBE") });
            var valueText = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(valueText, 1); row.Children.Add(valueText); parent.Children.Add(row);
        }
        var context = Section(T("Контекстное окно", "Context window"));
        Row(context, T("Максимум модели", "Model maximum"), info.Maximum);
        Row(context, T("Настроенный контекст", "Configured context"), info.Configured);
        Row(context, T("Лимит генерации", "Generation limit"), info.Generation);
        Hint(context, info.Source);
        Hint(context, T("Размер и лимит изменяются во вкладках «Загрузка» и «Генерация».",
            "Change context size and generation limits in Loading and Generation."));
        var history = Section(T("История", "History"));
        Row(history, T("Передача истории", "History delivery"), info.HistoryEnabled ? T("Включена", "Enabled") : T("Выключена", "Disabled"));
        if(local)
        {
            fullHistoryCheck=new CheckBox {Content=T("Полная история","Full History"),IsChecked=LocalFullHistory,
                Margin=UiLayout.SectionGapMargin};
            history.Children.Add(fullHistoryCheck);
            fullHistoryCheck.Checked+=(_,_)=>{LocalFullHistory=true;if(historyLimitBox!=null)historyLimitBox.IsEnabled=false;};
            fullHistoryCheck.Unchecked+=(_,_)=>{LocalFullHistory=false;if(historyLimitBox!=null)historyLimitBox.IsEnabled=true;};
        }
        historyLimitBox=new TextBox {Text=HistoryTokenLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            IsEnabled=!local||!LocalFullHistory};
        AttachIntegerStep(historyLimitBox,1);
        history.Children.Add(SettingRow(T("Лимит истории, токены","History limit, tokens"),
            T("История выбирается с конца; пересекающее лимит сообщение включается целиком.",
              "History is selected from the end; the message crossing the limit is included in full."),historyLimitBox));
        Hint(history, info.HistoryDescription);
        Hint(history, T("Переключатель истории находится в главном окне.", "The history switch is in the main window."));
        var instructions = Section(T("Инструкции", "Instructions"));
        TextBox Editor(string label, string description, string value)
        {
            instructions.Children.Add(new TextBlock { Text = label, Margin = UiLayout.SectionTopMargin });
            Hint(instructions, description);
            var box = new TextBox { Text = value, AcceptsReturn = true, AcceptsTab = true, Height = 140,
                TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = UiLayout.SectionGapMargin };
            instructions.Children.Add(box);
            return box;
        }
        globalInstructionsBox = Editor(T("Общие инструкции", "Global instructions"),
            T("Применяются ко всем чатам.", "Apply to all chats."), info.GlobalInstructions);
        chatInstructionsBox = Editor(T("Инструкции текущего чата", "Current chat instructions"),
            T("Дополняют общие инструкции только в этом чате.", "Supplement global instructions in this chat only."), info.ChatInstructions);
    }

    void AddGenerationSettings(StackPanel body, bool local, bool canReason, ThinkingSupport thinkingSupport)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        var p = loadOriginal ?? new ModelProfile();
        bool editable = local && loadOriginal != null;
        string unavailable = local ? T("Выберите локальную модель.", "Select a local model.") :
            T("Этот параметр не передаётся существующим транспортом OpenAI.", "This parameter is not sent by the existing OpenAI transport.");
        void Hint(StackPanel parent, string text) => parent.Children.Add(new TextBlock
        {
            Text = text, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });
        StackPanel Section(string title)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
            return content;
        }
        void Field(StackPanel parent, string key, string label, string value, string description, bool multiline = false)
        {
            bool enabled=editable || (!local && key=="max");
            var box = new TextBox { Text = enabled ? (!local && key=="max" ? (CloudMaxTokens==0?"Auto":CloudMaxTokens.ToString()) : value) : "", IsEnabled = enabled };
            generationFields[key] = box;
            var defaults = new ModelProfile();
            string? factory = key switch {
                "temperature" => defaults.Temperature.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "topP" => defaults.TopP.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "topK" => defaults.TopK.ToString(), "minP" => defaults.MinP.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "repeat" => defaults.RepeatPenalty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "frequency" => defaults.FrequencyPenalty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "presence" => defaults.PresencePenalty.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "max" => "Auto", "seed" => defaults.Seed.ToString(), _ => null
            };
            string? stepHint = key switch {
                "temperature" => "0.05", "topP" or "minP" or "repeat" => "0.01",
                "frequency" or "presence" => "0.1", "stop" => null, _ => "1"
            };
            string hint = description + (factory==null?"":T(" По умолчанию: ", " Default: ")+factory+".") +
                (stepHint==null?"":T(" Шаг: ", " Step: ")+stepHint+".") + (enabled ? "" : " " + unavailable);
            if (multiline)
            {
                box.AcceptsReturn = true; box.Height = 80; box.TextWrapping = TextWrapping.Wrap;
                parent.Children.Add(new TextBlock { Text = label });
                parent.Children.Add(box);
                Hint(parent, hint);
            }
            else if (key is "temperature" or "topP" or "minP" or "repeat" or "frequency" or "presence")
            {
                var (min, max, step) = GenerationSliderRange(key);
                double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double initial);
                var slider = new System.Windows.Controls.Slider {
                    Minimum=min, Maximum=max, Value=Math.Clamp(initial,min,max), TickFrequency=step,
                    SmallChange=step, LargeChange=step*5, IsSnapToTickEnabled=true,
                    IsEnabled=enabled, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,6,0)
                };
                slider.Style=(Style)FindResource("OrfenSliderStyle");
                bool syncing=false;
                slider.ValueChanged += (_, e) => {
                    if(syncing)return;
                    syncing=true;
                    box.Text=Math.Round(e.NewValue, 4).ToString("0.####",System.Globalization.CultureInfo.InvariantCulture);
                    syncing=false;
                };
                box.TextChanged += (_, _) => {
                    if(syncing || !double.TryParse(box.Text.Trim().Replace(',','.'),System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,out double n) || !double.IsFinite(n) || n<min || n>max)return;
                    syncing=true;slider.Value=n;syncing=false;
                };
                var editor=new Grid();
                editor.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
                editor.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(76) });
                editor.Children.Add(slider);Grid.SetColumn(box,1);editor.Children.Add(box);
                parent.Children.Add(SettingRow(label,hint,editor));
            }
            else
            {
                AttachIntegerStep(box,1);
                parent.Children.Add(SettingRow(label, hint, box));
            }
        }
        string N(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var sampling = Section(T("Выборка", "Sampling"));
        Field(sampling, "temperature", "Temperature", N(p.Temperature), T("Выше значение — разнообразнее ответы. 0–2.", "Higher values increase variety. 0–2."));
        Field(sampling, "topP", "Top P", N(p.TopP), T("Ограничивает выбор суммарной вероятностью. 0–1.", "Limits selection by cumulative probability. 0–1."));
        Field(sampling, "topK", "Top K", p.TopK.ToString(), T("Число наиболее вероятных вариантов; 0 отключает. 0–1000.", "Number of top candidates; 0 disables. 0–1000."));
        Field(sampling, "minP", "Min P", N(p.MinP), T("Отсекает маловероятные варианты; 0 отключает. 0–1.", "Filters unlikely tokens; 0 disables. 0–1."));
        var penalties = Section(T("Контроль повторений", "Repetition control"));
        Field(penalties, "repeat", "Repeat Penalty", N(p.RepeatPenalty), T("Уменьшает повторы; 1 отключает штраф. 0–2.", "Reduces repetition; 1 disables the penalty. 0–2."));
        Field(penalties, "frequency", "Frequency Penalty", N(p.FrequencyPenalty), T("Учитывает частоту повторений. −2–2.", "Penalizes tokens by frequency. −2–2."));
        Field(penalties, "presence", "Presence Penalty", N(p.PresencePenalty), T("Учитывает появление токена ранее. −2–2.", "Penalizes tokens that appeared earlier. −2–2."));
        var limits = Section(T("Ограничения генерации", "Generation limits"));
        Field(limits, "max", "Max Tokens", p.MaxTokens==0?"Auto":p.MaxTokens.ToString(), T("Auto использует свободный бюджет контекста с учётом технического резерва. Число задаёт верхний предел.", "Auto uses the available context budget after the technical reserve. A number sets an upper limit."));
        Field(limits, "seed", "Seed", p.Seed.ToString(), T("−1 — случайный выбор; фиксированное число помогает повторить результат.", "−1 is random; a fixed number helps repeat results."));
        Field(limits, "stop", "Stop Sequences", string.Join(Environment.NewLine, p.StopSequences),
            T("По одной строке. Генерация останавливается перед совпадением.", "One per line. Generation stops before a match."), true);
        var reasoning = Section(T("Рассуждения", "Reasoning"));
        bool thinkingAvailable = editable && thinkingSupport == ThinkingSupport.Supported;
        thinkingBox = new CheckBox { Content = T("Thinking", "Thinking"), IsThreeState = true, IsChecked = thinkingAvailable ? p.ThinkingEnabled : null,
            IsEnabled = thinkingAvailable, Margin = UiLayout.SectionGapMargin };
        void UpdateThinkingLabel() => thinkingBox.Content = thinkingBox.IsChecked switch
        {
            true => T("Thinking · Вкл.", "Thinking · On"),
            false => T("Thinking · Выкл.", "Thinking · Off"),
            _ => T("Thinking · Авто", "Thinking · Auto")
        };
        thinkingBox.Checked += (_, _) => UpdateThinkingLabel();
        thinkingBox.Unchecked += (_, _) => UpdateThinkingLabel();
        thinkingBox.Indeterminate += (_, _) => UpdateThinkingLabel();
        UpdateThinkingLabel();
        reasoning.Children.Add(thinkingBox);
        Hint(reasoning, thinkingAvailable ? T("Переключает режимы Auto, On и Off. Auto использует поведение шаблона.", "Cycles through Auto, On and Off. Auto uses the template default.") :
            !local ? T("Thinking относится к локальным моделям.", "Thinking applies to local models.") :
            T("Поддержка переключения не подтверждена шаблоном загруженной модели.", "The loaded model template has not confirmed switching support."));
        effortBox = new ComboBox { IsEnabled = !local && canReason, Margin = UiLayout.SectionGapMargin };
        foreach (var (value, label) in new (string?, string)[] { (null, T("По умолчанию", "Default")), ("low", "Low"), ("medium", "Medium"), ("high", "High") })
            effortBox.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        effortBox.SelectedItem = effortBox.Items.Cast<ComboBoxItem>().FirstOrDefault(x => Equals(x.Tag, CloudEffort)) ?? effortBox.Items[0];
        reasoning.Children.Add(SettingRow("Reasoning Effort", !local && canReason ? T("Уровень рассуждений для выбранной модели OpenAI.", "Reasoning level for the selected OpenAI model.") :
            T("Доступно для поддерживаемых моделей OpenAI.", "Available for supported OpenAI models."), effortBox));
        if (editable)
        {
            var reset = new Button { Content = T("По умолчанию", "Defaults"), Padding = UiLayout.ButtonPadding,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = UiLayout.SectionTopMargin };
            reset.Click += (_, _) =>
            {
                var defaults = new ModelProfile();
                foreach (var (key, value) in new Dictionary<string, string> {
                    ["temperature"] = N(defaults.Temperature), ["topP"] = N(defaults.TopP), ["topK"] = defaults.TopK.ToString(),
                    ["minP"] = N(defaults.MinP), ["repeat"] = N(defaults.RepeatPenalty), ["frequency"] = N(defaults.FrequencyPenalty),
                    ["presence"] = N(defaults.PresencePenalty), ["max"] = defaults.MaxTokens==0?"Auto":defaults.MaxTokens.ToString(), ["seed"] = defaults.Seed.ToString(), ["stop"] = "" })
                    generationFields[key].Text = value;
                if (thinkingAvailable) thinkingBox.IsChecked = defaults.ThinkingEnabled;
            };
            body.Children.Add(reset);
            Hint(body, T("Сбрасывает параметры генерации этой модели. Параметры загрузки сохраняются.", "Resets this model's generation settings. Loading settings are retained."));
        }
    }

    void AddLoadSettings(StackPanel body)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        var p = loadOriginal ?? new ModelProfile();
        if (loadOriginal == null)
            body.Children.Add(new TextBlock
            {
                Text = T("Эти параметры относятся к локальной загрузке GGUF. Для OpenAI ими управляет сервис.",
                    "These settings apply to local GGUF loading. OpenAI manages these parameters on its service."),
                TextWrapping = TextWrapping.Wrap, Margin = UiLayout.SectionGapMargin
            });
        var fields = new StackPanel { IsEnabled = loadOriginal != null };
        body.Children.Add(fields);
        fields.Children.Add(new TextBlock
        {
            Text = T("Изменения вступят в силу после перезагрузки модели.", "Changes take effect after reloading the model."),
            TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrush8C8C8C"), Margin = UiLayout.SectionGapMargin
        });
        StackPanel Section(string title)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title,
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            fields.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
            return content;
        }
        void Hint(StackPanel parent, string text) => parent.Children.Add(new TextBlock
        {
            Text = text, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsHintStyle")
        });
        TextBox Field(StackPanel parent, string key, string label, int value, string hint)
        {
            var box = new TextBox { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            var defaults = new ModelProfile();
            var policyDefaults = defaults.MemoryPolicy;
            string factory = key switch {
                "context" => defaults.ContextSize.ToString(), "threads" => "0", "prompt" => "0",
                "batch" => defaults.BatchSize.ToString(), "micro" => defaults.MicroBatchSize.ToString(),
                "maximum" => policyDefaults.MaximumGiB.ToString(), "reserve" => policyDefaults.ReserveGiB.ToString(),
                "safety" => policyDefaults.SafetyPercent.ToString(), "additional" => policyDefaults.AdditionalGiB.ToString(), _ => ""
            };
            hint += T(" По умолчанию: ", " Default: ")+factory+T(". Шаг: ", ". Step: ")+(key=="context"?"256":"1")+".";
            loadFields.Add(key, box);
            AttachIntegerStep(box,key=="context"?256:1);
            parent.Children.Add(SettingRow(label, hint, box));
            return box;
        }
        var context = Section(T("Контекстное окно", "Context window"));
        contextMode = new ComboBox { Margin = UiLayout.SectionGapMargin };
        contextMode.Items.Add(T("Автоматически (рекомендуется)", "Automatic (recommended)"));
        contextMode.Items.Add(T("Вручную", "Manual"));
        contextMode.SelectedIndex = p.AutomaticContext ? 0 : 1;
        context.Children.Add(SettingRow(T("Режим контекста", "Context mode"), T("При загрузке модели Auto рассчитывает размер по GGUF и доступной RAM. Вручную используется заданный размер.",
            "At model load, Auto calculates the size from GGUF and available RAM. Manual uses the specified size."), contextMode));
        var size = Field(context, "context", T("Размер контекстного окна", "Context size"), p.ContextSize,
            T("Ручной размер в токенах, от 512 до 1 048 576.", "Manual size in tokens, from 512 to 1,048,576."));
        var perf = Section(T("Производительность", "Performance"));
        Field(perf, "threads", T("Потоки CPU", "CPU threads"), p.Threads,
            T("0 — автоматический выбор llama.cpp.", "0 lets llama.cpp choose automatically."));
        Field(perf, "prompt", T("Потоки обработки промпта", "Prompt processing threads"), p.PromptThreads,
            T("0 — использовать настройку CPU.", "0 uses the CPU thread setting."));
        Field(perf, "batch", "Batch", p.BatchSize, T("Логический пакет промпта, 32–4096.", "Logical prompt batch, 32–4096."));
        Field(perf, "micro", "Microbatch", p.MicroBatchSize, T("Физический пакет, 32–2048, не больше Batch.", "Physical batch, 32–2048, at most Batch."));
        var memory = Section(T("Управление памятью", "Memory management"));
        loadMode = new ComboBox { Margin = UiLayout.SectionGapMargin };
        foreach (var (value, label) in new[] {
            ("auto", T("Авто (рекомендуется)", "Auto (recommended)")), ("mmap", "Memory map"),
            ("none", T("Без memory map", "No memory map")), ("mlock", T("Фиксировать в RAM (mlock)", "Lock in RAM (mlock)")),
            ("mmap+mlock", "Memory map + mlock") })
            loadMode.Items.Add(new ComboBoxItem { Content = label, Tag = value });
        loadMode.SelectedItem = loadMode.Items.Cast<ComboBoxItem>().FirstOrDefault(x => Equals(x.Tag, p.LoadMode)) ?? loadMode.Items[0];
        memory.Children.Add(SettingRow(T("Режим загрузки модели", "Model load mode"), null, loadMode));
        Hint(memory, T("Определяет способ размещения весов модели в памяти.", "Controls how model weights are placed in memory."));
        var policy = p.MemoryPolicy ?? new();
        var budget = new StackPanel();
        memory.Children.Add(budget);
        Hint(budget, T("Бюджет применяется при автоматическом выборе контекста.", "The budget applies to automatic context selection."));
        Field(budget, "maximum", T("Максимальный бюджет RAM, ГиБ", "Maximum RAM budget, GiB"), policy.MaximumGiB,
            T("0 — без фиксированного ограничения.", "0 means no fixed cap."));
        Field(budget, "reserve", T("Резерв RAM, ГиБ", "RAM reserve, GiB"), policy.ReserveGiB,
            T("Объём свободной памяти, оставляемый системе.", "Free memory reserved for the system."));
        Field(budget, "safety", T("Процентный запас, %", "Safety margin, %"), policy.SafetyPercent,
            T("Дополнительный запас к расчётной потребности.", "Extra margin on estimated memory use."));
        Field(budget, "additional", T("Дополнительный запас, ГиБ", "Additional reserve, GiB"), policy.AdditionalGiB,
            T("Фиксированный запас сверх процентного.", "Fixed reserve in addition to the percentage margin."));
        void UpdateMode()
        {
            bool automatic = contextMode.SelectedIndex == 0;
            size.IsEnabled = !automatic;
            budget.IsEnabled = automatic;
        }
        contextMode.SelectionChanged += (_, _) => UpdateMode();
        UpdateMode();
    }

    bool TryReadLoadSettings()
    {
        if (effortBox?.SelectedItem is ComboBoxItem effort && effortBox.IsEnabled)
            CloudEffort = effort.Tag as string;
        if(generationFields.TryGetValue("max",out var maxField) && maxField.IsEnabled && loadOriginal==null)
        {
            if(string.Equals(maxField.Text.Trim(),"Auto",StringComparison.OrdinalIgnoreCase))CloudMaxTokens=0;
            else if(!int.TryParse(maxField.Text.Trim(),out int value)||value<0) { if(loadError!=null){loadError.Text=AppText.Pick("Max Tokens: Auto или положительное число.","Max Tokens must be Auto or a positive integer.");loadError.Visibility=Visibility.Visible;} return false; }
            else CloudMaxTokens=value;
        }
        if (loadOriginal == null || contextMode == null || loadMode == null) return true;
        try
        {
            int Read(string key)
            {
                if (int.TryParse(loadFields[key].Text.Trim(), System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int value)) return value;
                throw new FormatException(AppText.Pick("Введите целое число во всех полях загрузки.", "Enter an integer in each loading field."));
            }
            var p = loadOriginal.Copy();
            p.AutomaticContext = contextMode.SelectedIndex == 0;
            p.ContextSize = Read("context"); p.Threads = Read("threads"); p.PromptThreads = Read("prompt");
            p.BatchSize = Read("batch"); p.MicroBatchSize = Read("micro");
            p.LoadMode = ((ComboBoxItem)loadMode.SelectedItem).Tag.ToString()!;
            p.MemoryPolicy = new() { MaximumGiB = Read("maximum"), ReserveGiB = Read("reserve"),
                SafetyPercent = Read("safety"), AdditionalGiB = Read("additional") };
            if (generationFields.Count != 0 && generationFields["temperature"].IsEnabled)
            {
                string Value(string key) => generationFields[key].Text.Trim();
                double Number(string key)
                {
                    if (double.TryParse(Value(key).Replace(',', '.'), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)) return value;
                    throw new FormatException(AppText.Pick("Введите корректное число для " + key + ".", "Enter a valid number for " + key + "."));
                }
                int Integer(string key)
                {
                    if (int.TryParse(Value(key), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int value)) return value;
                    throw new FormatException(AppText.Pick("Введите целое число для " + key + ".", "Enter an integer for " + key + "."));
                }
                p.Temperature = Number("temperature"); p.TopP = Number("topP"); p.TopK = Integer("topK"); p.MinP = Number("minP");
                p.RepeatPenalty = Number("repeat"); p.FrequencyPenalty = Number("frequency"); p.PresencePenalty = Number("presence");
                p.MaxTokens = string.Equals(Value("max"),"Auto",StringComparison.OrdinalIgnoreCase)?0:Integer("max"); p.Seed = Integer("seed");
                p.StopSequences = Value("stop").Split(['\r','\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
            if (thinkingBox?.IsEnabled == true) p.ThinkingEnabled = thinkingBox.IsChecked;
            }
            var error = p.Validate();
            if (error != null) throw new FormatException(error);
            LoadProfile = p;
            if (loadError != null) loadError.Visibility = Visibility.Collapsed;
            return true;
        }
        catch (FormatException ex)
        {
            if (loadError != null) { loadError.Text = ex.Message; loadError.Visibility = Visibility.Visible; }
            return false;
        }
    }

    internal void AddVoiceTab(Func<StackPanel, Action> build, bool enabled)
    {
        var body = new StackPanel { Margin = UiLayout.PanelPadding };
        var tab = new TabItem
        {
            Header = AppText.Pick("Озвучивание", "Speech"),
            IsEnabled = enabled,
            Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenTabItemStyle"),
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body }
        };
        tabs.Items.Add(tab);
        tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == tabs && tabs.SelectedItem == tab && SaveVoiceSettings == null)
            {
                var content = new StackPanel();
                body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content });
                SaveVoiceSettings = build(content);
            }
        };
    }

    void RequestAgentAction(string action)
    {
        if (!TryReadLoadSettings() || !TryReadExecutionOptions()) return;
        if(historyLimitBox!=null && (!int.TryParse(historyLimitBox.Text,System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture,out int limit)||limit<1))
        {
            loadError!.Text=AppText.Pick("Лимит истории должен быть положительным целым числом.","History limit must be a positive integer.");
            loadError.Visibility=Visibility.Visible;return;
        }
        if(apiWorkLimitBox!=null && ggufWorkLimitBox!=null)
        {
            if(!int.TryParse(apiWorkLimitBox.Text,out int api)||api<1||!int.TryParse(ggufWorkLimitBox.Text,out int gguf)||gguf<1)
            {
                if(loadError!=null){loadError.Text=AppText.Pick("Лимиты рабочего контекста должны быть положительными целыми числами.",
                    "Working context limits must be positive integers.");loadError.Visibility=Visibility.Visible;}
                return;
            }
            ApiWorkingContextLimit=api;GgufWorkingContextLimit=gguf;
        }
        if(historyLimitBox!=null)HistoryTokenLimit=int.Parse(historyLimitBox.Text,System.Globalization.CultureInfo.InvariantCulture);
        ApplyAgentSettings = true;
        RequestedEditor = action;
        DialogResult = true;
    }

    bool TryReadExecutionOptions()
    {
        if (iterationBox == null || secondsBox == null || preparationBox == null) return true;
        if (!int.TryParse(iterationBox.Text, out int iterations) || iterations < 0 ||
            !int.TryParse(secondsBox.Text, out int seconds) || seconds < 0 || seconds > 86400 ||
            !int.TryParse(preparationBox.Text, out int preparation) || preparation < 1 || preparation > 600)
        {
            if (agentTab != null) tabs.SelectedItem = agentTab;
            if (loadError != null)
            {
                loadError.Text = AppText.Pick("Проверьте лимиты агента: итерации ≥ 0, время задачи 0–86400 с, подготовка 1–600 с.",
                    "Check agent limits: iterations ≥ 0, task time 0–86400 s, preparation 1–600 s.");
                loadError.Visibility = Visibility.Visible;
            }
            return false;
        }
        ExecutionOptions = new(iterations, seconds, preparation);
        return true;
    }

    void AddAgentSettings(StackPanel body, string section)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        StackPanel target = body;
        void Section(string title)
        {
            target = new StackPanel();
            target.Children.Add(new TextBlock { Text = title, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = target });
        }
        void Option(string label, bool initial, Action<bool> set)
        {
            var box = new CheckBox { Content = label, IsChecked = initial, Margin = UiLayout.SectionGapMargin };
            box.Checked += (_, _) => set(true);
            box.Unchecked += (_, _) => set(false);
            target.Children.Add(box);
        }
        void Hint(string text) => target.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrushBEBEBE"),
            Margin = UiLayout.SectionGapMargin
        });
        void ActionButton(string label, string action)
        {
            var button = new Button { Content = label, Padding = UiLayout.ButtonPadding,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = UiLayout.SectionTopMargin };
            button.Click += (_, _) => RequestAgentAction(action);
            target.Children.Add(button);
        }
        if (section == "Память")
        {
            Section(T("Чтение памяти", "Memory Read"));
            Option(T("Чтение памяти", "Memory Read"), Modules.MemoryRead, v => Modules.MemoryRead = v);
            Hint(T("Разрешает агенту читать рабочую память задачи через memory_read.",
                "Allows the agent to read task working memory through memory_read."));
            Section(T("Запись памяти", "Memory Write"));
            var mode = new ComboBox { Margin = UiLayout.SectionGapMargin };
            foreach (var label in new[] { T("Выключена", "Off"), T("По запросу", "On request"), T("Автоматическая", "Automatic") })
                mode.Items.Add(label);
            mode.SelectedIndex = (int)Modules.MemoryWrite;
            target.Children.Add(SettingRow(T("Режим записи", "Write mode"), null, mode));
            var description = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrushBEBEBE"),
                Margin = UiLayout.SectionGapMargin };
            void DescribeMode() => description.Text = mode.SelectedIndex switch
            {
                0 => T("Запись в память запрещена.", "Memory writing is disabled."),
                1 => T("Запись разрешена для задачи, если сообщение начинается с /remember.",
                    "Writing is authorized for a task when the message starts with /remember."),
                2 => T("Агент может самостоятельно обновлять рабочую память без /remember.",
                    "The agent may update working memory without /remember."),
                _ => ""
            };
            mode.SelectionChanged += (_, _) =>
            {
                if (mode.SelectedIndex >= 0) Modules.MemoryWrite = (MemoryWriteMode)mode.SelectedIndex;
                DescribeMode();
            };
            DescribeMode();
            target.Children.Add(description);
        }
        else if (section == "Агент")
        {
            TextBox Field(string label, int value, string hint)
            {
                var box = new TextBox { Text = value.ToString() };
                AttachIntegerStep(box,1);
                target.Children.Add(SettingRow(label, hint, box));
                return box;
            }
            Section(T("Ограничения", "Limits"));
            iterationBox = Field(T("Лимит итераций", "Iteration limit"), executionOriginal.MaxIterations,
                T("Максимум рабочих итераций агента. 0 — без лимита.", "Maximum agent work iterations. 0 means unlimited."));
            secondsBox = Field(T("Лимит времени задачи, с", "Task time limit, s"), executionOriginal.MaxSeconds,
                T("Ограничивает длительность задачи. 0 — без лимита, максимум 86400 с.", "Limits task duration. 0 means unlimited, maximum 86400 s."));
            preparationBox = Field(T("Время подготовки контекста, с", "Context preparation timeout, s"), executionOriginal.PreparationTimeoutSeconds,
                T("Тайм-аут подготовки и подсчёта контекста локальным движком, 1–600 с.", "Local engine context preparation and counting timeout, 1–600 s."));
            Section(T("Рабочий контекст", "Working context"));
            apiWorkLimitBox=Field(T("Лимит API, токены","API limit, tokens"),ApiWorkingContextLimit,
                T("Мягкий лимит последних блоков операций для API.","Soft limit for recent operation blocks on API."));
            ggufWorkLimitBox=Field(T("Лимит GGUF, токены","GGUF limit, tokens"),GgufWorkingContextLimit,
                T("Мягкий лимит последних блоков операций для GGUF.","Soft limit for recent operation blocks on GGUF."));
            Section(T("Взаимодействие", "Interaction"));
            Option(T("Комментирование действий", "Comment on actions"), Modules.CommentActions, v => Modules.CommentActions = v);
            Hint(T("Добавляет агенту инструкцию комментировать свои действия.", "Instructs the agent to comment on its actions."));
            Section(T("Окружение", "Environment"));
            var refresh = new Button { Content = T("Обновить паспорт окружения", "Refresh environment passport"),
                Padding = UiLayout.ButtonPadding, HorizontalAlignment = HorizontalAlignment.Left, Margin = UiLayout.SectionGapMargin };
            refresh.Click += (_, _) => { refreshEnvironment(); refresh.Content = T("Паспорт обновится при следующем запросе", "Passport will refresh on next use"); };
            target.Children.Add(refresh);
            Hint(T("Сбрасывает сохранённый паспорт. Проверка окружения выполняется при следующем обращении.",
                "Invalidates the cached passport. Environment checks run on the next use."));
        }
        else
        {
            void ExperimentalOption(string title, bool value, Action<bool> set, string hint)
            {
                var block = new StackPanel();
                var box = new CheckBox { Content = title, IsChecked = value, Margin = UiLayout.SectionGapMargin };
                box.Checked += (_, _) => set(true);
                box.Unchecked += (_, _) => set(false);
                block.Children.Add(box);
                block.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap,
                    Foreground = OrfenPalette.Get("TextBrushBEBEBE"), Margin = UiLayout.SectionGapMargin });
                body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = block });
            }
            ExperimentalOption(T("Наблюдение за задачей · Task Observation", "Task Observation"), Modules.TaskObservation,
                v => Modules.TaskObservation = v,
                T("Учитывает результаты операций и записывает кандидаты завершения задачи в архив.",
                    "Tracks operation results and records completion candidates in the archive."));
            ExperimentalOption(T("Наблюдение за фактами · Evidence Observation", "Evidence Observation"), Modules.EvidenceObservation,
                v => Modules.EvidenceObservation = v,
                T("Записывает наблюдаемые операции, изменения и противоречия; данные доступны в диагностике.",
                    "Records observed operations, changes and contradictions for diagnostics."));
            ExperimentalOption(T("Восстановление инструментальных вызовов · Tool Recovery", "Tool Recovery"), Modules.ToolRecovery,
                v => Modules.ToolRecovery = v,
                T("При обрыве вызова по лимиту длины допускает одну попытку повторного формирования при наличии бюджета.",
                    "Allows one retry for an interrupted tool call at the length limit when budget remains."));
            Section("Context Inspector");
            Option("Context Inspector", InspectorEnabled, v => InspectorEnabled = v);
            Hint(T("Сохраняет запросы и ответы модели для диагностики контекста.", "Saves model requests and responses for context diagnostics."));
            ActionButton(T("Очистить снимки", "Clear snapshots"), "clear");
            var analysis = new StackPanel();
            analysis.Children.Add(new TextBlock { Text = T("Анализ памяти", "Memory analysis"),
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsCaptionStyle") });
            var initial = new CheckBox { Content = T("Первоначальный анализ", "Initial analysis"),
                IsChecked = Modules.InitialAnalysis, Margin = UiLayout.SectionGapMargin };
            initial.Checked += (_, _) => Modules.InitialAnalysis = true;
            initial.Unchecked += (_, _) => Modules.InitialAnalysis = false;
            analysis.Children.Add(initial);
            var periodic = new CheckBox { Content = T("Периодический анализ", "Periodic analysis"),
                IsChecked = Modules.PeriodicAnalysis, Margin = UiLayout.SectionGapMargin };
            analysis.Children.Add(periodic);
            var interval = new TextBox { Text = Modules.AnalysisInterval.ToString(), IsEnabled = Modules.PeriodicAnalysis,
                Margin = UiLayout.SectionGapMargin };
            AttachIntegerStep(interval,1);
            periodic.Checked += (_, _) => { Modules.PeriodicAnalysis = true; interval.IsEnabled = true; };
            periodic.Unchecked += (_, _) => { Modules.PeriodicAnalysis = false; interval.IsEnabled = false; };
            interval.TextChanged += (_, _) => { if (int.TryParse(interval.Text, out int n) && n is >= 1 and <= 1000) Modules.AnalysisInterval = n; };
            analysis.Children.Add(SettingRow(T("Интервал групп вызовов", "Interval in tool groups"), null, interval));
            analysis.Children.Add(new TextBlock
            {
                Text = T("Начальный и периодический анализ отдельными запросами формируют и пересматривают рабочую память. Требуется разрешение записи. Интервал — 1–1000 групп рабочих вызовов.",
                    "Initial and periodic analysis use separate model requests to create and revise working memory. Writing must be authorized. Interval: 1–1000 groups of work calls."),
                TextWrapping = TextWrapping.Wrap, Foreground = OrfenPalette.Get("TextBrushBEBEBE"), Margin = UiLayout.SectionGapMargin
            });
            body.Children.Add(new Border { Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = analysis });
        }
    }

    static void AddModelBlocks(StackPanel body, ModelPanelInfo model)
    {
        string T(string ru, string en) => AppText.Pick(ru, en);
        void Group(string title, string? hint, params (string Label, string Value)[] rows)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock
            {
                Text = title, Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSectionTitleStyle"),
                Margin = UiLayout.SectionGapMargin
            });
            foreach (var (label, value) in rows)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.Children.Add(new TextBlock
                {
                    Text = label, Foreground = OrfenPalette.Get("TextBrushBEBEBE"),
                    TextWrapping = TextWrapping.Wrap
                });
                var field = new TextBlock
                {
                    Text = value, TextWrapping = TextWrapping.Wrap,
                    Foreground = OrfenPalette.Get(value == T("Не определено", "Unknown") ||
                        value == T("Не применимо", "Not applicable") ? "TextBrush8C8C8C" : "TextBrushD0D0D0")
                };
                Grid.SetColumn(field, 1);
                row.Children.Add(field);
                content.Children.Add(row);
            }
            if (hint != null) content.Children.Add(new TextBlock
            {
                Text = hint, TextWrapping = TextWrapping.Wrap,
                Foreground = OrfenPalette.Get("TextBrush8C8C8C"), Margin = UiLayout.SectionTopMargin
            });
            body.Children.Add(new Border
            {
                Style = OrfenAuxiliaryTheme.ResourceStyle("OrfenSettingsSectionStyle"), Child = content
            });
        }
        Group(T("Модель", "Model"), null,
            (T("Название", "Name"), model.Name), (T("Источник", "Source"), model.Source),
            (T("Архитектура", "Architecture"), model.Architecture),
            (T("Квантизация", "Quantization"), model.Quantization),
            (T("Общий размер файлов", "Total file size"), model.FileSize));
        Group(T("Подключение", "Connection"),
            T("Для OpenAI состояние отражает подключение в Orfen. Доступность API проверяется при запросе.",
              "For OpenAI, the state reflects the Orfen connection. API availability is checked on request."),
            (T("Состояние", "State"), model.Connection),
            (T("Путь / идентификатор", "Path / identifier"), model.Identifier),
            (T("Протокол", "Protocol"), model.Protocol), (T("API-ключ", "API key"), model.ApiKey));
        Group(T("Возможности", "Capabilities"),
            T("Контекст при загрузке — размер окна движка, не остаток свободных токенов. Облачный предел не подтверждён.",
              "Loaded context is the engine window size, not the remaining token budget. The cloud limit is unverified."),
            (T("Максимальный контекст", "Maximum context"), model.MaximumContext),
            (T("Доступный контекст", "Available context"), model.ActiveContext),
            (T("Системная роль", "System role"), model.SystemRole),
            (T("Вызовы инструментов", "Tool calls"), model.Tools),
            (T("Управление рассуждениями", "Reasoning control"), model.Reasoning));
    }
}
