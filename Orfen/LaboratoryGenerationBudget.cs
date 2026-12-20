namespace Orfen;

public class LaboratoryGenerationLimitException(string message):Exception(message);

public sealed class LaboratoryContextLimitException(string message):LaboratoryGenerationLimitException(message);

public static class LaboratoryGenerationBudget
{
    public const int MinimumResponse = 256;
    public const int LocalChatReserve = 256;
    public const int LocalAgentReserve = 1024;
    public const int CloudReserve = 4096;

    // A zero manual limit means Auto. Limits are upper bounds, never reservations.
    public static int Output(int context, long input, int reserve, int? modelMaximum=null, int manual=0)
    {
        long available = Math.Max(0L, (long)context - Math.Max(0L,input) - Math.Max(0,reserve));
        if (modelMaximum is > 0) available = Math.Min(available, modelMaximum.Value);
        if (manual > 0) available = Math.Min(available, manual);
        return (int)Math.Min(int.MaxValue, available);
    }
    public static int Minimum(int manual) => manual > 0 ? Math.Min(MinimumResponse, manual) : MinimumResponse;
    public static int Require(int available, int manual=0)
    {
        if (available < Minimum(manual))
        {
#if WINDOWS
            TaskMonitor.Current?.StopBudget("context-limit");
#endif
            throw new LaboratoryContextLimitException(AppText.Pick("Недостаточно контекста для ответа.", "Insufficient context for a response."));
        }
        return available;
    }
    public static int DeliveryGenerationReserve(int available)=>Math.Min(4096,Math.Max(0,available/4));
    public static int Calculate(int contextSize,int serializedRequestCharacters) =>
        Output(contextSize, ((long)Math.Max(0,serializedRequestCharacters)+3)/4, LocalAgentReserve);
}

// Selection never mutates the saved conversation. The current user turn and
// instructions are mandatory; older messages are admitted as a contiguous suffix.
internal static class ChatHistorySelection
{
    internal static async Task<IReadOnlyList<ChatMessage>> SelectAsync(
        IReadOnlyList<ChatMessage> saved, bool history, IReadOnlyList<ChatMessage> instructions,
        int context, int reserve, int manual,
        Func<IReadOnlyList<ChatMessage>,CancellationToken,Task<long>> count,
        CancellationToken token,
        Func<IReadOnlyList<ChatMessage>,CancellationToken,Task<long?>>? verify=null,
        int? historyLimit=null, Action<long,int>? historyStats=null)
    {
        var candidates=saved.Where(m=>m.role is not ("system" or "activity")).ToArray();
        int current=Array.FindLastIndex(candidates,m=>m.role=="user");
        if(current<0)current=candidates.Length;
        int first=history?0:current;
        IReadOnlyList<ChatMessage> Build(int start)=>instructions.Concat(candidates.Skip(start)).ToArray();
        bool Fits(long n)=>LaboratoryGenerationBudget.Output(context,n,reserve)>=LaboratoryGenerationBudget.Minimum(manual);
        async Task<bool> Check(IReadOnlyList<ChatMessage> messages,bool confirm)
        {
            token.ThrowIfCancellationRequested();
            long n=await count(messages,token);
            if(Fits(n))return true;
            if(confirm && verify!=null && await verify(messages,token) is long exact)return Fits(exact);
            return false;
        }
        // Find the shortest suffix reaching the soft limit. The crossing message
        // is included; the current request and instructions are mandatory.
        if(history && historyLimit is > 0 && current>0)
        {
            long baseline=await count(Build(current),token);
            int lo=0,hi=current-1,chosen=0;
            while(lo<=hi)
            {
                int mid=lo+(hi-lo)/2;
                long size=Math.Max(0,await count(Build(mid),token)-baseline);
                if(size>=historyLimit.Value){chosen=mid;lo=mid+1;}
                else hi=mid-1;
            }
            first=chosen;
        }
        async Task<IReadOnlyList<ChatMessage>> Finish(IReadOnlyList<ChatMessage> selected)
        {
            if(historyStats!=null)
            {
                int includedStart=selected.Count-instructions.Count;
                long total=await count(selected,token);
                long baseline=await count(Build(current),token);
                historyStats(Math.Max(0,total-baseline),Math.Max(0,current-(includedStart-1)));
            }
            return selected;
        }
        var full=Build(first);
        if(await Check(full,true))return await Finish(full);
        var mandatory=first==current?full:Build(current);
        if(first==current || !await Check(mandatory,true))
            throw new LaboratoryContextLimitException(AppText.Pick(
                "Текущий запрос и обязательные инструкции не помещаются в контекст модели.",
                "The current request and required instructions do not fit the model context."));
        int low=first+1,high=current;
        var best=mandatory;
        while(low<=high)
        {
            int mid=low+(high-low)/2;
            var candidate=Build(mid);
            if(await Check(candidate,false)){best=candidate;high=mid-1;}
            else low=mid+1;
        }
        return await Finish(best);
    }
}
