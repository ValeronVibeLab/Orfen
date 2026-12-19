namespace Orfen;

public static class InstructionComposer
{
    public static IReadOnlyList<ChatMessage> FullDevelopmentHistory(IReadOnlyList<ChatMessage> saved,bool includeHistory,string? common,string? chat)
    {
        if(string.Equals(common?.Trim(),chat?.Trim(),StringComparison.Ordinal))chat=null;
        var result=new List<ChatMessage>();
        var instructions=Compose(common,chat);
        if(!string.IsNullOrWhiteSpace(instructions))result.Add(new ChatMessage("system",instructions));
        if(includeHistory)result.AddRange(saved.Where(m=>m.role is not ("system" or "activity")));
        else if(saved.LastOrDefault(m=>m.role=="user") is { } last)result.Add(last);
        return result;
    }
    public static string Compose(string? commonInstructions,string? chatInstructions)
    {
        var parts=new List<string>();
        if(!string.IsNullOrWhiteSpace(commonInstructions))parts.Add("# Общие инструкции пользователя\n"+commonInstructions.Trim());
        if(!string.IsNullOrWhiteSpace(chatInstructions))parts.Add("# Инструкции текущего чата\n"+chatInstructions.Trim());
        return string.Join("\n\n",parts);
    }
}
