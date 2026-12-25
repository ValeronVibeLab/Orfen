using System.IO;
using System.Text.Json;

namespace Orfen;

public sealed class ChatSession : System.ComponentModel.INotifyPropertyChanged
{
    public Guid Id { get; set; } = Guid.NewGuid();
    string title = AppText.DefaultChatTitle;
    public string Title
    {
        get => title;
        set
        {
            if (title == value) return;
            title = value;
            PropertyChanged?.Invoke(this, new(nameof(Title)));
            RefreshDisplayTitle();
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayTitle => AppText.IsDefaultChatTitle(Title) ? AppText.DefaultChatTitle : Title;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public void RefreshDisplayTitle() => PropertyChanged?.Invoke(this, new(nameof(DisplayTitle)));
    public string Instructions { get; set; } = string.Empty;
    public List<ChatMessage> Messages { get; set; } = [];
    public List<ModelResponseMeasurement> Measurements { get; set; } = [];
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public override string ToString() => Title;
}

public sealed class ChatStore
{
    public int Version { get; set; } = 3;
    public string SystemInstructions { get; set; } = string.Empty;
    public Guid? CurrentChatId { get; set; }
    public List<ChatSession> Chats { get; set; } = [];
}

public static class ChatStorage
{
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public static string DataPath => Path.Combine(OrfenData.ProfileRoot, "chats.json");

    internal static void RestoreLegacy(ChatSession chat)
    {
        for(int i=0;i<chat.Messages.Count;i++)
        {
            var message=chat.Messages[i];
            if(message.role!="assistant"||!string.IsNullOrEmpty(message.ModelKey))continue;
            var measurement=chat.Measurements.LastOrDefault(x=>x.MessageId==message.Id);
            if(measurement!=null&&!string.IsNullOrEmpty(measurement.ModelKey))
                chat.Messages[i]=message with {ModelKey=measurement.ModelKey,ModelName=measurement.ModelName};
        }
    }

    public static ChatStore Load()
    {
        try
        {
            if(!File.Exists(DataPath))return new();
            var store=JsonSerializer.Deserialize<ChatStore>(File.ReadAllText(DataPath),JsonOptions)??new();
            store.SystemInstructions??=string.Empty;
            foreach(var chat in store.Chats){chat.Instructions??=string.Empty;chat.Messages??=[];chat.Measurements??=[];RestoreLegacy(chat);}
            return store;
        }
        catch(Exception ex)
        {
            try{File.Copy(DataPath,$"{DataPath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}",false);}catch{}
            AppDiagnostics.Log($"chat storage read failed: {ex.Message}");
            return new();
        }
    }

    public static void Save(ChatStore store)
    {
        try
        {
            store.Version=3;var directory=Path.GetDirectoryName(DataPath)!;Directory.CreateDirectory(directory);
            var temporary=DataPath+".tmp";File.WriteAllText(temporary,JsonSerializer.Serialize(store,JsonOptions));
            File.Move(temporary,DataPath,true);
        }
        catch(Exception ex){AppDiagnostics.Log($"chat storage write failed: {ex.Message}");}
    }
}
