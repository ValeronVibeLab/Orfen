using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Orfen;

public partial class ModelSettingsWindow : Window
{
    readonly ModelProfile original;
    readonly bool modelLoaded;
    readonly ThinkingSupport thinkingSupport;
    readonly ContextPlan? contextPlan;
    public ModelProfile? Result { get; private set; }
    public bool RequiresReload => Result!=null&&!Result.SameLoadSettings(original);

    public ModelSettingsWindow(string modelPath,ModelProfile profile,bool modelLoaded,ContextPlan? contextPlan=null,ThinkingSupport thinkingSupport=ThinkingSupport.Unknown)
    {
        InitializeComponent();
        string iconPath=Path.Combine(AppContext.BaseDirectory,"Assets","OrfenIcon.ico");
        if(File.Exists(iconPath))
        {
            using var icon=File.OpenRead(iconPath);
            Icon=System.Windows.Media.Imaging.BitmapFrame.Create(icon,System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        }
        WindowPlacementSettings.AttachChromeMaximizeHook(this);WindowPlacementSettings.AttachAuxiliary(this,"model-settings");SourceInitialized+=(_,_)=>WindowPlacementSettings.FitWindowToMonitor(this,0.96,0.96);
        MemoryPolicyPanel.Expanded+=(_,_)=>Dispatcher.InvokeAsync(()=>UiLayout.FitContent(this,SettingsScroll));
        original=profile.Copy();
        ThinkingModeBox.IsEnabled=thinkingSupport==ThinkingSupport.Supported;
        ThinkingModeBox.Content=AppText.Pick("Режим рассуждения","Reasoning mode");
        ThinkingModeHint.Text=thinkingSupport switch
        {
            ThinkingSupport.Supported=>AppText.Pick("Управление поддерживается шаблоном загруженной модели.","The loaded model template supports switching."),
            ThinkingSupport.Unsupported=>AppText.Pick("Шаблон не поддерживает переключение enable_thinking. Встроенное рассуждение может оставаться включённым.","The template does not support enable_thinking. Built-in reasoning may remain active."),
            _=>AppText.Pick("Поддержка не определена. Загрузите модель для проверки шаблона.","Support is unknown. Load the model to check its template.")
        };
        this.thinkingSupport=thinkingSupport;this.modelLoaded=modelLoaded;this.contextPlan=contextPlan;ModelNameText.Text=Path.GetFileName(modelPath);ModelNameText.ToolTip=modelPath;ApplyLanguage();Fill(profile);
        string previous=contextPlan==null?"—":contextPlan.ContextSize.ToString("N0");
        void Describe()
        {
            string planned=ContextModeBox.SelectedIndex==0?AppText.Pick("Авто","Auto"):ContextSizeBox.Text;
            ModelHintText.Text=AppText.Pick("Контекст · последняя загрузка: ","Context · last load: ")+previous+
                AppText.Pick(" · при следующей загрузке: "," · next load: ")+planned;
        }
        ContextModeBox.SelectionChanged+=(_,_)=>Describe();
        ContextSizeBox.TextChanged+=(_,_)=>Describe();
        Describe();
    }
    void ApplyLanguage()
    {
        Title=AppText.Pick("Настройки модели — Orfen","Model settings — Orfen");
        AnswerTab.Header=AppText.Pick("Ответ","Response");
        ContextTab.Header=AppText.Pick("Контекст модели","Model context");
        LoadTab.Header=AppText.Pick("Загрузка","Loading");
        TitleHeaderText.Text=AppText.Pick("Orfen — Настройки модели","Orfen — Model settings");
        ModelHintText.Text=AppText.Pick("Параметры сохраняются отдельно для этого GGUF-файла.","Settings are saved separately for this GGUF file.");
        GenerationCaptionText.Text=AppText.Pick("Генерация — применяется к следующему ответу","Generation — applies to the next response");
        TempHintText.Text=AppText.Pick("0 — предсказуемо, большее значение — разнообразнее.","0 is deterministic; higher values increase variety.");
        TopPHintText.Text=AppText.Pick("Ограничивает выбор суммарной вероятностью.","Limits selection by cumulative probability.");
        TopKHintText.Text=AppText.Pick("Количество наиболее вероятных вариантов; 0 отключает.","Number of top candidates; 0 disables.");
        MinPHintText.Text=AppText.Pick("Отсекает слишком маловероятные варианты; 0 отключает.","Filters out unlikely tokens; 0 disables.");
        RepeatHintText.Text=AppText.Pick("1 отключает штраф; большее значение уменьшает повторы.","1 disables penalty; higher values reduce repetition.");
        FreqHintText.Text=AppText.Pick("Штрафует слова пропорционально частоте повторения.","Penalizes tokens proportionally to repetition frequency.");
        PresHintText.Text=AppText.Pick("Штрафует уже встречавшиеся элементы текста.","Penalizes tokens that already appeared in the text.");
        SeedHintText.Text=AppText.Pick("−1 — случайный; фиксированное число повышает повторяемость.","−1 is random; a fixed number improves repeatability.");
        MaxTokensLabelText.Text=AppText.Pick("Максимум токенов ответа","Max response tokens");
        MaxTokensHintText.Text=AppText.Pick("Ограничивает длину ответа и резервируется в контексте.","Limits response length and is reserved in context.");
        StopSeqLabelText.Text=AppText.Pick("Стоп-последовательности — по одной на строке","Stop sequences — one per line");
        StopSeqHintText.Text=AppText.Pick("Генерация остановится до вывода совпавшей строки.","Generation stops before outputting a matched line.");
        ContextCaptionText.Text=AppText.Pick("Контекст — требует перезагрузки модели","Context — requires model reload");
        ContextModeLabelText.Text=AppText.Pick("Режим","Mode");
        ContextAutoItem.Content=AppText.Pick("Автоматически (рекомендуется)","Automatic (recommended)");
        ContextManualItem.Content=AppText.Pick("Вручную","Manual");
        ContextSizeLabelText.Text=AppText.Pick("Размер контекста","Context size");
        MemoryPolicyPanel.Header=AppText.Pick("Расширенные настройки автоматического контекста","Advanced automatic context settings");
        MemoryMaximumLabel.Text=AppText.Pick("Максимальный бюджет RAM, ГиБ","Maximum RAM budget, GiB");
        MemoryMaximumHint.Text=AppText.Pick("0 — без фиксированного ограничения.","0 means no fixed cap.");
        MemoryReserveLabel.Text=AppText.Pick("Резерв свободной RAM, ГиБ","Free RAM reserve, GiB");
        MemorySafetyLabel.Text=AppText.Pick("Страховочный коэффициент, %","Safety margin, %");
        MemoryAdditionalLabel.Text=AppText.Pick("Дополнительный резерв, ГиБ","Additional reserve, GiB");
        AutomaticContextText.Text=AppText.Pick("Автоматический контекст будет рассчитан при загрузке.","Automatic context will be calculated on load.");
        ModelContextLimitText.Text=AppText.Pick("Предел модели: определяется из GGUF","Model limit: detected from GGUF");
        ContextMemoryText.Text=AppText.Pick("Расчётная память: определяется при загрузке","Estimated memory: calculated on load");
        HistoryTrimNoteText.Text=AppText.Pick("Full History сохраняет рабочую историю без сокращения. При заполнении контекста выполнение приостанавливается.","Full History retains working history. Execution pauses when the context is full.");
        PerfCaptionText.Text=AppText.Pick("Производительность — требует перезагрузки модели","Performance — requires model reload");
        ThreadsLabelText.Text=AppText.Pick("Потоки CPU","CPU threads");
        ThreadsHintText.Text=AppText.Pick("0 — автоматический выбор llama.cpp.","0 — automatic selection by llama.cpp.");
        PromptThreadsLabelText.Text=AppText.Pick("Потоки обработки промпта","Prompt processing threads");
        PromptThreadsHintText.Text=AppText.Pick("0 — использовать настройку CPU.","0 — use CPU threads setting.");
        BatchHintText.Text=AppText.Pick("Логический пакет обработки промпта; стандарт 2048.","Logical prompt batch size; default 2048.");
        MicroBatchHintText.Text=AppText.Pick("Физический пакет; меньше расход памяти, стандарт 512.","Physical batch size; lower memory usage, default 512.");
        LoadModeLabelText.Text=AppText.Pick("Режим загрузки памяти","Memory load mode");
        LoadModeAutoItem.Content=AppText.Pick("Авто (рекомендуется)","Auto (recommended)");
        LoadModeNoneItem.Content=AppText.Pick("Без memory map","No memory map");
        LoadModeMlockItem.Content=AppText.Pick("Фиксировать в RAM (mlock)","Lock in RAM (mlock)");
        GpuHiddenHintText.Text=AppText.Pick("GPU-настройки скрыты: установленная сборка llama.cpp не обнаружила доступных GPU-устройств.","GPU settings hidden: the installed llama.cpp build detected no available GPU devices.");
        ReloadWarningText.Text=AppText.Pick("Изменены параметры загрузки. Они вступят в силу после выгрузки и повторной загрузки модели.","Load parameters changed. They will take effect after unloading and reloading the model.");
        DefaultsButton.Content=AppText.Pick("По умолчанию","Defaults");
        CancelButton.Content=AppText.Pick("Отмена","Cancel");
        ApplyButton.Content=AppText.Pick("Применить","Apply");
    }
    void Window_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        var columns=ActualWidth<764?1:2;
        if(GenerationGrid.Columns!=columns)GenerationGrid.Columns=columns;
        if(PerformanceGrid.Columns!=columns)PerformanceGrid.Columns=columns;
    }

    void Fill(ModelProfile p)
    {
        ThinkingModeBox.IsChecked=thinkingSupport==ThinkingSupport.Supported&&p.ThinkingEnabled;
        TemperatureBox.Text=Number(p.Temperature);TopPBox.Text=Number(p.TopP);TopKBox.Text=p.TopK.ToString();MinPBox.Text=Number(p.MinP);
        RepeatPenaltyBox.Text=Number(p.RepeatPenalty);FrequencyPenaltyBox.Text=Number(p.FrequencyPenalty);PresencePenaltyBox.Text=Number(p.PresencePenalty);
        SeedBox.Text=p.Seed.ToString();MaxTokensBox.Text=p.MaxTokens.ToString();StopSequencesBox.Text=string.Join(Environment.NewLine,p.StopSequences);
        ContextSizeBox.Text=p.ContextSize.ToString();ThreadsBox.Text=p.Threads.ToString();PromptThreadsBox.Text=p.PromptThreads.ToString();
        var policy=p.MemoryPolicy??new();
        MemoryMaximumBox.Text=policy.MaximumGiB.ToString(CultureInfo.InvariantCulture);
        MemoryReserveBox.Text=policy.ReserveGiB.ToString(CultureInfo.InvariantCulture);
        MemorySafetyBox.Text=policy.SafetyPercent.ToString(CultureInfo.InvariantCulture);
        MemoryAdditionalBox.Text=policy.AdditionalGiB.ToString(CultureInfo.InvariantCulture);
        ContextModeBox.SelectedIndex=p.AutomaticContext?0:1;UpdateContextMode();
        if(contextPlan!=null){var tok=AppText.Pick("токенов","tokens");var gb=AppText.Pick("ГБ","GB");AutomaticContextText.Text=AppText.Pick($"Контекст: автоматически, {contextPlan.ContextSize:N0} {tok}",$"Context: automatic, {contextPlan.ContextSize:N0} {tok}");ModelContextLimitText.Text=AppText.Pick($"Предел модели: {contextPlan.ModelMaximum:N0} {tok}",$"Model limit: {contextPlan.ModelMaximum:N0} {tok}");ContextMemoryText.Text=contextPlan.Describe();}
        BatchSizeBox.Text=p.BatchSize.ToString();MicroBatchSizeBox.Text=p.MicroBatchSize.ToString();
        LoadModeBox.SelectedItem=LoadModeBox.Items.Cast<ComboBoxItem>().FirstOrDefault(x=>Equals(x.Tag,p.LoadMode))??LoadModeBox.Items[0];
        ReloadWarningText.Visibility=Visibility.Collapsed;ErrorText.Text="";
    }

    void Apply_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            var p=new ModelProfile{ProfileVersion=2,AutomaticContext=ContextModeBox.SelectedIndex==0,Temperature=Double(TemperatureBox,"Temperature"),TopP=Double(TopPBox,"Top P"),TopK=Int(TopKBox,"Top K"),MinP=Double(MinPBox,"Min P"),RepeatPenalty=Double(RepeatPenaltyBox,"Repeat Penalty"),FrequencyPenalty=Double(FrequencyPenaltyBox,"Frequency Penalty"),PresencePenalty=Double(PresencePenaltyBox,"Presence Penalty"),Seed=Int(SeedBox,"Seed"),MaxTokens=Int(MaxTokensBox,AppText.Pick("Максимум токенов","Max tokens")),StopSequences=StopSequencesBox.Text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct().ToList(),ContextSize=Int(ContextSizeBox,AppText.Pick("Размер контекста","Context size")),Threads=Int(ThreadsBox,AppText.Pick("Потоки CPU","CPU threads")),PromptThreads=Int(PromptThreadsBox,AppText.Pick("Потоки промпта","Prompt threads")),BatchSize=Int(BatchSizeBox,"Batch"),MicroBatchSize=Int(MicroBatchSizeBox,"Microbatch"),LoadMode=((ComboBoxItem)LoadModeBox.SelectedItem).Tag?.ToString()??"auto",ThinkingEnabled=thinkingSupport==ThinkingSupport.Supported?ThinkingModeBox.IsChecked==true:original.ThinkingEnabled};
            p.MemoryPolicy=new(){MaximumGiB=Int(MemoryMaximumBox,MemoryMaximumLabel.Text),ReserveGiB=Int(MemoryReserveBox,MemoryReserveLabel.Text),
                SafetyPercent=Int(MemorySafetyBox,MemorySafetyLabel.Text),AdditionalGiB=Int(MemoryAdditionalBox,MemoryAdditionalLabel.Text)};
            var error=p.Validate();if(error!=null){ErrorText.Text=error;return;}Result=p;ReloadWarningText.Visibility=modelLoaded&&!p.SameLoadSettings(original)?Visibility.Visible:Visibility.Collapsed;DialogResult=true;
        }
        catch(FormatException ex){ErrorText.Text=ex.Message;}
    }

    void Defaults_Click(object sender,RoutedEventArgs e)=>Fill(new());
    void ContextMode_Changed(object sender,SelectionChangedEventArgs e)=>UpdateContextMode();
    void UpdateContextMode(){if(ContextSizeBox==null||ContextModeBox==null)return;var automatic=ContextModeBox.SelectedIndex==0;ContextSizeBox.IsEnabled=!automatic;if(MemoryPolicyPanel!=null)MemoryPolicyPanel.Visibility=automatic?Visibility.Visible:Visibility.Collapsed;ContextSizeHint.Text=automatic?AppText.Pick("Рассчитывается перед загрузкой по GGUF и доступной RAM.","Calculated before loading from GGUF and available RAM."):AppText.Pick("Индивидуальное ручное значение для этой модели.","Custom manual value for this model.");}
    void Cancel_Click(object sender,RoutedEventArgs e){DialogResult=false;}
    void Title_MouseLeftButtonDown(object sender,MouseButtonEventArgs e){if(e.ButtonState==MouseButtonState.Pressed)DragMove();}
    static string Number(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    static double Double(System.Windows.Controls.TextBox box,string name){if(double.TryParse(box.Text.Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var value))return value;throw new FormatException(AppText.Pick($"«{name}»: введите число.",$"\"{name}\": enter a number."));}
    static int Int(System.Windows.Controls.TextBox box,string name){if(int.TryParse(box.Text.Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out var value))return value;throw new FormatException(AppText.Pick($"«{name}»: введите целое число.",$"\"{name}\": enter an integer."));}
}
