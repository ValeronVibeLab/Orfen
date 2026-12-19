using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Orfen;

public sealed record ContextMemoryPolicy
{
    public int MaximumGiB { get; init; }=0;
    public int ReserveGiB { get; init; }=8;
    public int SafetyPercent { get; init; }=5;
    public int AdditionalGiB { get; init; }=1;
    public string? Validate()=>MaximumGiB is <0 or >1024 || ReserveGiB is <0 or >1024 ||
        SafetyPercent is <0 or >1000 || AdditionalGiB is <0 or >1024
        ?AppText.Pick("Недопустимые параметры бюджета RAM.","Invalid RAM budget settings."):null;
}

public sealed class ModelProfile
{
    public int ProfileVersion { get; set; }
    public bool AutomaticContext { get; set; } = true;
    public ContextMemoryPolicy MemoryPolicy { get; set; }=new();
    public double Temperature { get; set; } = 0.5;
    public double TopP { get; set; } = 0.95;
    public int TopK { get; set; } = 40;
    public double MinP { get; set; } = 0.05;
    public double RepeatPenalty { get; set; } = 1.0;
    public double FrequencyPenalty { get; set; }
    public double PresencePenalty { get; set; }
    public int Seed { get; set; } = -1;
    public int MaxTokens { get; set; } = 5280;
    public List<string> StopSequences { get; set; } = [];
    public int ContextSize { get; set; } = 32768;
    public int Threads { get; set; }
    public int PromptThreads { get; set; }
    public int BatchSize { get; set; } = 2048;
    public int MicroBatchSize { get; set; } = 512;
    public string LoadMode { get; set; } = "auto";
    public bool ThinkingEnabled { get; set; }

    public ModelProfile Copy() => new()
    {
        ProfileVersion=ProfileVersion,AutomaticContext=AutomaticContext,MemoryPolicy=(MemoryPolicy??new()) with{},Temperature=Temperature,TopP=TopP,TopK=TopK,MinP=MinP,RepeatPenalty=RepeatPenalty,
        FrequencyPenalty=FrequencyPenalty,PresencePenalty=PresencePenalty,Seed=Seed,MaxTokens=MaxTokens,
        StopSequences=[..StopSequences],ContextSize=ContextSize,Threads=Threads,PromptThreads=PromptThreads,
        BatchSize=BatchSize,MicroBatchSize=MicroBatchSize,LoadMode=LoadMode,ThinkingEnabled=ThinkingEnabled
    };

    public bool SameLoadSettings(ModelProfile other) =>
        AutomaticContext==other.AutomaticContext&&(!AutomaticContext||(MemoryPolicy??new())==(other.MemoryPolicy??new()))&&ContextSize==other.ContextSize&&Threads==other.Threads&&PromptThreads==other.PromptThreads&&
        BatchSize==other.BatchSize&&MicroBatchSize==other.MicroBatchSize&&
        string.Equals(LoadMode,other.LoadMode,StringComparison.OrdinalIgnoreCase);

    public string? Validate()
    {
        MemoryPolicy??=new();
        if(MemoryPolicy.Validate() is { } policyError)return policyError;
        if(Temperature is <0 or >2)return AppText.Pick("Temperature должна быть от 0 до 2.","Temperature must be between 0 and 2.");
        if(TopP is <0 or >1)return AppText.Pick("Top P должен быть от 0 до 1.","Top P must be between 0 and 1.");
        if(TopK is <0 or >1000)return AppText.Pick("Top K должен быть от 0 до 1000.","Top K must be between 0 and 1000.");
        if(MinP is <0 or >1)return AppText.Pick("Min P должен быть от 0 до 1.","Min P must be between 0 and 1.");
        if(RepeatPenalty is <0 or >2)return AppText.Pick("Repeat Penalty должен быть от 0 до 2.","Repeat Penalty must be between 0 and 2.");
        if(FrequencyPenalty is <-2 or >2)return AppText.Pick("Frequency Penalty должен быть от −2 до 2.","Frequency Penalty must be between −2 and 2.");
        if(PresencePenalty is <-2 or >2)return AppText.Pick("Presence Penalty должен быть от −2 до 2.","Presence Penalty must be between −2 and 2.");
        if(Seed < -1)return AppText.Pick("Seed должен быть −1 (случайный) или неотрицательным.","Seed must be −1 (random) or non-negative.");
        if(ContextSize is <512 or >1048576)return AppText.Pick("Контекст должен быть от 512 до 1 048 576 токенов.","Context must be between 512 and 1,048,576 tokens.");
        if(MaxTokens is <1 or >8192)return AppText.Pick("Максимум ответа должен быть от 1 до 8192 токенов.","Max response tokens must be between 1 and 8192.");
        if(MaxTokens+256>=ContextSize)return AppText.Pick("Контекст должен превышать максимум ответа минимум на 256 токенов.","Context must exceed max response tokens by at least 256.");
        var logical=Environment.ProcessorCount;
        if(Threads<0||Threads>logical)return AppText.Pick($"Потоки CPU: от 0 (авто) до {logical}.",$"CPU threads: from 0 (auto) to {logical}.");
        if(PromptThreads<0||PromptThreads>logical)return AppText.Pick($"Потоки промпта: от 0 (как CPU) до {logical}.",$"Prompt threads: from 0 (same as CPU) to {logical}.");
        if(BatchSize is <32 or >4096)return AppText.Pick("Batch должен быть от 32 до 4096.","Batch must be between 32 and 4096.");
        if(MicroBatchSize is <32 or >2048)return AppText.Pick("Microbatch должен быть от 32 до 2048.","Microbatch must be between 32 and 2048.");
        if(MicroBatchSize>BatchSize)return AppText.Pick("Microbatch не может превышать Batch.","Microbatch cannot exceed Batch.");
        if(LoadMode is not ("auto" or "mmap" or "none" or "mlock" or "mmap+mlock"))return AppText.Pick("Неизвестный режим загрузки памяти.","Unknown memory load mode.");
        StopSequences??=[];
        if(StopSequences.Count>64)return AppText.Pick("Допускается не более 64 стоп-последовательностей.","At most 64 stop sequences are allowed.");
        if(StopSequences.Any(x=>x.Length>256))return AppText.Pick("Стоп-последовательность не должна превышать 256 символов.","Stop sequence must not exceed 256 characters.");
        return null;
    }
}

public sealed class ModelProfileStore
{
    public Dictionary<string,ModelProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    static string PathName => Path.Combine(OrfenData.ProfileRoot,"model-profiles.json");
    static readonly JsonSerializerOptions JsonOptions=new(){WriteIndented=true};

    public static ModelProfileStore Load()
    {
        try
        {
            var loaded=JsonSerializer.Deserialize<ModelProfileStore>(File.ReadAllText(PathName),JsonOptions)??new();
            loaded.Profiles=new Dictionary<string,ModelProfile>(loaded.Profiles,StringComparer.OrdinalIgnoreCase);
            loaded.MigrateLegacyProfiles();
            return loaded;
        }
        catch{return new();}
    }

    public ModelProfile Get(string modelPath)
    {
        var key=Normalize(modelPath);
        if(!Profiles.TryGetValue(key,out var profile))return new();
        return profile.Copy();
    }

    public void MigrateLegacyProfiles(){foreach(var profile in Profiles.Values)if(profile.ProfileVersion<2){profile.AutomaticContext=false;profile.ProfileVersion=2;}}

    public void Set(string modelPath,ModelProfile profile)
    {
        var error=profile.Validate();if(error!=null)throw new ArgumentException(error,nameof(profile));
        profile.ProfileVersion=2;Profiles[Normalize(modelPath)]=profile.Copy();
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";
        File.WriteAllText(temporary,JsonSerializer.Serialize(this,JsonOptions));File.Move(temporary,PathName,true);
    }

    public void Reset(string modelPath)
    {
        Profiles.Remove(Normalize(modelPath));
        var folder=Path.GetDirectoryName(PathName)!;Directory.CreateDirectory(folder);var temporary=PathName+".tmp";
        File.WriteAllText(temporary,JsonSerializer.Serialize(this,JsonOptions));File.Move(temporary,PathName,true);
    }

    static string Normalize(string path)=>Path.GetFullPath(path).Trim().ToUpperInvariant();
}
