namespace Orfen;

/// <summary>Thread-safe FIFO queue of additions for one running laboratory task.</summary>
public sealed class LaboratorySupplementQueue
{
    readonly object sync=new();
    readonly Queue<ChatMessage> supplements=new();

    public bool HasPending { get { lock(sync)return supplements.Count>0; } }

    public void Add(string text)=>Add(new ChatMessage("user",text));
    public void Add(ChatMessage message)
    {
        if(string.IsNullOrWhiteSpace(message.content))return;
        lock(sync)supplements.Enqueue(message);
    }

    public IReadOnlyList<string> TakeAll()=>TakeMessages().Select(m=>m.content).ToArray();
    public IReadOnlyList<ChatMessage> TakeMessages()
    {
        lock(sync)
        {
            var result=supplements.ToArray();
            supplements.Clear();
            return result;
        }
    }
}
