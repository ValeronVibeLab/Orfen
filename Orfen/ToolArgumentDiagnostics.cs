using System.IO;
using System.Text;
using System.Text.Json;

namespace Orfen;

public sealed class ToolArgumentParseException : IOException
{
    public string? FinishReason { get; }
    public int? PromptTokens { get; }
    public int? CompletionTokens { get; }
    public int MaxTokens { get; }
    public string ToolName { get; }
    public int ToolCallCount { get; }
    public int ArgumentsLength { get; }
    public string SafeArgumentsFragment { get; }
    public string ParserErrorType { get; }
    public long? BytePosition { get; }
    public long? LineNumber { get; }
    public ToolArgumentParseException(string toolName,int toolCallCount,string arguments,string? finishReason,int? promptTokens,int? completionTokens,int maxTokens,JsonException inner,string provider="llama-server")
        : base(AppText.Pick($"{provider} вернул некорректные аргументы инструмента «{toolName}».",$"{provider} returned invalid arguments for tool \"{toolName}\"."),inner)
    {
        ToolName=toolName;ToolCallCount=toolCallCount;ArgumentsLength=arguments.Length;FinishReason=finishReason;PromptTokens=promptTokens;CompletionTokens=completionTokens;MaxTokens=maxTokens;
        ParserErrorType=inner.GetType().Name;BytePosition=inner.BytePositionInLine;LineNumber=inner.LineNumber;SafeArgumentsFragment=ToolArgumentDiagnostics.SafeFragment(arguments,inner.BytePositionInLine);
    }
}

public static class ToolArgumentDiagnostics
{
    internal static JsonElement Parse(string name,int count,string raw,string? finish,int? prompt,int? completion,int maxTokens)
    {
        try { using var document=JsonDocument.Parse(raw);return document.RootElement.Clone(); }
        catch(JsonException error) { throw new ToolArgumentParseException(name,count,raw,finish,prompt,completion,maxTokens,error,"OpenAI API"); }
    }
    static readonly HashSet<string> KnownKeys=new(StringComparer.Ordinal){"path","source_path","destination_path","content","old_text","new_text","executable","arguments","working_directory","timeout_seconds"};
    public static string SafeFragment(string arguments,long? bytePosition)
    {
        if(string.IsNullOrEmpty(arguments))return "<empty>";
        var position=(int)Math.Clamp(bytePosition??0,0,arguments.Length);var start=Math.Max(0,position-100);var end=Math.Min(arguments.Length,position+140);var source=arguments[start..end];var result=new StringBuilder(source.Length);
        for(var index=0;index<source.Length;)
        {
            if(source[index]!='"'){var character=source[index++];result.Append("{}[],:.-+0123456789eE \t\r\n".Contains(character)?character:'?');continue;}
            var tokenStart=++index;var escaped=false;
            while(index<source.Length)
            {
                var character=source[index++];if(escaped){escaped=false;continue;}if(character=='\\'){escaped=true;continue;}if(character=='"')break;
            }
            var closed=index<=source.Length&&index>tokenStart&&source[index-1]=='"';var token=closed?source[tokenStart..(index-1)]:string.Empty;var lookahead=index;while(lookahead<source.Length&&char.IsWhiteSpace(source[lookahead]))lookahead++;
            result.Append('"').Append(closed&&lookahead<source.Length&&source[lookahead]==':'&&KnownKeys.Contains(token)?token:"…").Append('"');
        }
        return result.ToString();
    }
}
