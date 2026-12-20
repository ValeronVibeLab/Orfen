using Orfen;

internal static class HistoryLimitChecks
{
    internal static async Task Run()
    {
        var messages=new[]{new ChatMessage("system","old"),new ChatMessage("user","1111"),
            new ChatMessage("assistant","2222"),new ChatMessage("user","3333"),
            new ChatMessage("assistant","4444"),new ChatMessage("user","now")};
        var instructions=new[]{new ChatMessage("system","rules")};
        Task<long> Count(IReadOnlyList<ChatMessage> m,CancellationToken _) => Task.FromResult(m.Sum(x=>(long)x.content.Length));
        long tokens=-1;int excluded=-1;
        var selected=await ChatHistorySelection.SelectAsync(messages,true,instructions,1000,0,1,Count,
            CancellationToken.None,historyLimit:5,historyStats:(n,e)=>{tokens=n;excluded=e;});
        if(selected.Count!=4||selected[1].content!="3333"||tokens!=8||excluded!=2)
            throw new Exception($"Unexpected soft selection: {selected.Count}, {tokens}, {excluded}");
        selected=await ChatHistorySelection.SelectAsync(messages,false,instructions,1000,0,1,Count,
            CancellationToken.None,historyLimit:5);
        if(selected.Count!=2||selected[1].content!="now")throw new Exception("History off");
        selected=await ChatHistorySelection.SelectAsync(messages,true,instructions,20,0,1,Count,
            CancellationToken.None,historyLimit:100);
        if(selected.Count>=6)throw new Exception("Hard window not respected");
        try
        {
            await ChatHistorySelection.SelectAsync(messages,true,instructions,7,0,1,Count,CancellationToken.None,historyLimit:5);
            throw new Exception("Mandatory input must fail");
        }
        catch(LaboratoryContextLimitException){}
        Console.WriteLine("PASS: history limit, crossing message, history off, hard context and mandatory input");
    }
}
