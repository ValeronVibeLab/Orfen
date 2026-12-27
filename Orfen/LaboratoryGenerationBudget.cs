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
        int? historyLimit=null, Action<long,int>? historyStats=null,
        HistoryWindowCursor? window=null,string? selectionRevision=null)
    {
        var candidates=saved.Where(m=>m.role is not ("system" or "activity")).ToArray();
        var groups=HistoryWindowBoundary.GroupMessages(candidates);
        int current=groups.FindLastIndex(g=>g.Messages.Any(m=>m.role=="user"));
        if(current<0)current=groups.Count;
        var ids=groups.Select(g=>g.Id).ToArray();
        int first=window==null?0:HistoryWindowBoundary.ResolveStart(ids,current,window,
            HistoryWindowBoundary.CreateRevision(history,historyLimit,context,reserve,manual,selectionRevision,
                string.Join("\n",instructions.Select(m=>m.role+"\0"+m.content))));
        if(!history)first=current;
        IReadOnlyList<ChatMessage> Build(int start)=>instructions.Concat(groups.Skip(start).SelectMany(g=>g.Messages)).ToArray();
        long? mandatoryCount=null;
        async Task<long> MandatoryCount()
        {
            if(mandatoryCount.HasValue)return mandatoryCount.Value;
            mandatoryCount=await count(Build(current),token);return mandatoryCount.Value;
        }
        async Task<long> HistorySize(int start)
        {
            long total=await count(Build(start),token);
            long mandatory=await MandatoryCount();
            return Math.Max(0,total-mandatory);
        }
        bool Fits(long n)=>LaboratoryGenerationBudget.Output(context,n,reserve)>=LaboratoryGenerationBudget.Minimum(manual);
        async Task<bool> Check(IReadOnlyList<ChatMessage> messages,bool confirm)
        {
            token.ThrowIfCancellationRequested();
            long n=await count(messages,token);
            if(Fits(n))return true;
            if(confirm && verify!=null && await verify(messages,token) is long exact)return Fits(exact);
            return false;
        }
        if(history&&historyLimit is > 0&&current>0)
        {
            first=await HistoryWindowBoundary.TrimAfterOverflowAsync(first,current,historyLimit.Value,
                (start,_)=>HistorySize(start),token);
        }
        async Task<IReadOnlyList<ChatMessage>> Finish(IReadOnlyList<ChatMessage> selected)
        {
            if(historyStats!=null)
            {
                long total=await count(selected,token);
                long baseline=await MandatoryCount();
                int excluded=groups.Take(first).Sum(g=>g.Messages.Count);
                historyStats(Math.Max(0,total-baseline),excluded);
            }
            if(window!=null&&ids.Length>0)
                window.SetBoundary(ids[Math.Min(first,ids.Length-1)]);
            return selected;
        }
        var full=Build(first);
        if(first<current&&!await Check(full,true))
        {
            long mandatoryTokens=await MandatoryCount();
            long hardCapacity=Math.Max(0L,(long)context-reserve-LaboratoryGenerationBudget.Minimum(manual)-mandatoryTokens);
            long hardTarget=(long)Math.Floor(hardCapacity*HistoryWindowBoundary.RetainedFraction);
            first=await HistoryWindowBoundary.TrimToTargetAsync(first,current,hardTarget,(start,_)=>HistorySize(start),token);
            full=Build(first);
        }
        if(await Check(full,true))return await Finish(full);
        var mandatory=first==current?full:Build(current);
        if(first==current || !await Check(mandatory,true))
            throw new LaboratoryContextLimitException(AppText.Pick(
                "Текущий запрос и обязательные инструкции не помещаются в контекст модели.",
                "The current request and required instructions do not fit the model context."));
        int? hardStart=await HistoryWindowBoundary.FindEarliestFittingAsync(first,current,
            async start=>await Check(Build(start),false),token);
        if(hardStart is null)throw new LaboratoryContextLimitException(AppText.Pick(
            "Текущий запрос и обязательные инструкции не помещаются в контекст модели.",
            "The current request and required instructions do not fit the model context."));
        first=hardStart.Value;
        return await Finish(Build(first));
    }
}

public sealed class HistoryWindowCursor
{
    internal Guid? StartMessageId {get;private set;}
    internal string? Revision {get;private set;}
    internal object? WorkingAnchor {get;private set;}
    internal bool WorkingAnchorAfter {get;private set;}
    internal void Reset(){StartMessageId=null;Revision=null;WorkingAnchor=null;WorkingAnchorAfter=false;}
    internal void SetBoundary(Guid id)=>StartMessageId=id;
    internal void Prepare(string revision)
    {
        if(!string.Equals(Revision,revision,StringComparison.Ordinal))
        {StartMessageId=null;WorkingAnchor=null;WorkingAnchorAfter=false;Revision=revision;}
    }
    internal void SetWorkingBoundary(object? anchor,bool after=false)
    {WorkingAnchor=anchor;WorkingAnchorAfter=after;}
}

internal static class HistoryWindowBoundary
{
    internal sealed record HistoryBlock(Guid Id,IReadOnlyList<ChatMessage> Messages);
    internal const double RetainedFraction=0.75;
    internal static List<HistoryBlock> GroupMessages(IReadOnlyList<ChatMessage> messages)
    {
        var result=new List<(Guid Id,List<ChatMessage> Messages)>();Guid? active=null;
        foreach(var message in messages)
        {
            Guid id=message.HistoryGroupId??(message.role=="user"||active==null?message.Id:active.Value);
            if(result.Count==0||result[^1].Id!=id)result.Add((id,new()));
            result[^1].Messages.Add(message);active=id;
        }
        return result.Select(g=>new HistoryBlock(g.Id,g.Messages)).ToList();
    }
    internal static string CreateRevision(bool history,int? limit,int context,int reserve,int manual,string? extra,string instructions)
    {
        string value=$"{history}|{limit?.ToString(System.Globalization.CultureInfo.InvariantCulture)??"full"}|{context}|{reserve}|{manual}|{extra??string.Empty}|{instructions}";
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    }
    internal static int ResolveStart(IReadOnlyList<Guid> ids,int current,HistoryWindowCursor cursor,string revision)
    {
        cursor.Prepare(revision);
        if(cursor.StartMessageId is not Guid anchor)return 0;
        for(int i=0;i<ids.Count;i++)if(ids[i]==anchor)return i<=current?i:0;
        return 0;
    }
    internal static async Task<int> TrimAfterOverflowAsync(int start,int current,int limit,
        Func<int,CancellationToken,Task<long>> count,CancellationToken token)
    {
        if(start>=current||limit<=0||await count(start,token)<=limit)return start;
        int target=(int)Math.Floor(limit*RetainedFraction);
        return await TrimToTargetAsync(start,current,target,(first,_)=>count(first,token),token);
    }
    internal static async Task<int> TrimToTargetAsync(int start,int current,long target,
        Func<int,CancellationToken,Task<long>> count,CancellationToken token)
    {
        if(start>=current||await count(start,token)<=target)return start;
        int low=start,high=current;
        while(low<high)
        {
            token.ThrowIfCancellationRequested();int mid=low+(high-low)/2;
            if(await count(mid,token)<=target)high=mid;else low=mid+1;
        }
        return low;
    }
    internal static async Task<int?> FindEarliestFittingAsync(int start,int current,
        Func<int,Task<bool>> fits,CancellationToken token)
    {
        if(await fits(start))return start;
        if(start>=current||!await fits(current))return null;
        int low=start+1,high=current;
        while(low<high)
        {
            token.ThrowIfCancellationRequested();int mid=low+(high-low)/2;
            if(await fits(mid))high=mid;else low=mid+1;
        }
        return low;
    }
}
