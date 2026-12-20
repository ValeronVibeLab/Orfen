using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace Orfen;

// Approximation for text without a provider tokenizer. Counts are never reported as usage.
internal static class TextTokenEstimate
{
    internal static int Count(string text)
    {
        long tokens=0;int run=0,kind=0;
        void Flush()
        {
            if(run==0)return;
            int width=kind switch {1=>4,2=>2,3=>3,4=>8,_=>1};
            tokens+=(run+width-1)/width;run=0;
        }
        foreach(var rune in text.EnumerateRunes())
        {
            int value=rune.Value;
            int next=Rune.IsDigit(rune)?3:value is >=0x0400 and <=0x052f?2:
                Rune.IsLetter(rune)&&value<=0x024f?1:value==' '||value=='\t'?4:0;
            if(next==0){Flush();tokens++;kind=0;continue;}
            if(next!=kind){Flush();kind=next;}
            run++;
        }
        Flush();return (int)Math.Min(int.MaxValue,tokens);
    }
}

internal sealed record DeliveryTokenAccounting(int CharacterCount,int Utf16Units,int Utf8Bytes,
    int? EstimatedTokens,int? ExactTokens,string Method)
{
    internal static DeliveryTokenAccounting Measure(string text,int count,bool exact,string? method=null)
    {
        int characters=0;
        foreach(var rune in text.EnumerateRunes()) characters++;
        return new(characters,text.Length,Encoding.UTF8.GetByteCount(text),
            exact?null:count,exact?count:null,exact?"llama_server_tokenize":method??"utf8_bytes_estimate");
    }
}

internal static class ToolResultDelivery
{

    internal static readonly JsonSerializerOptions TextJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    internal sealed record Delivery(string Text,int OriginalCharacters,bool Partial);

    internal static Delivery Prepare(string text,Guid id,int available)
    {
        int limit=Math.Max(0,available);
        if(text.Length<=limit)return new(text,text.Length,false);
        int count=Math.Min(limit,text.Length);
        if(count>0&&char.IsHighSurrogate(text[count-1]))count--;
        string preview=text[..count];
        string header=$"[Неполный результат: {count}/{text.Length} символов; result_id={id:D}. "+
            $"Для продолжения вызови read_lines с result_id и offset_chars={count}. "+
            "Оригинал сохранён; отсутствие сведений в этой части не означает их отсутствия в оригинале.]\n";
        return new(header+preview,text.Length,true);
    }

    // Allocate spare tokens fairly, returning unused shares to larger results.
    internal static int[] Allocate(IReadOnlyList<int> sizes,int budget)
    {
        var allocation=new int[sizes.Count];
        var pending=Enumerable.Range(0,sizes.Count).ToList();
        int remaining=Math.Max(0,budget);
        while(pending.Count>0)
        {
            int share=remaining/pending.Count;
            var fitting=pending.Where(i=>sizes[i]<=share).ToArray();
            if(fitting.Length==0)
            {
                foreach(int i in pending){int n=Math.Min(sizes[i],remaining/pending.Count);allocation[i]=n;}
                // Distribute the remainder without exceeding the budget.
                int spare=remaining-pending.Sum(i=>allocation[i]);
                foreach(int i in pending){int extra=Math.Min(spare,sizes[i]-allocation[i]);allocation[i]+=extra;spare-=extra;}
                break;
            }
            foreach(int i in fitting){allocation[i]=sizes[i];remaining-=sizes[i];pending.Remove(i);}
        }
        return allocation;
    }
    internal static Delivery PrepareTokens(string text,Guid id,int tokenBudget,int fullTokens)
    {
        if(fullTokens<=tokenBudget)return new(text,text.Length,false);
        // Reserve room for the continuation notice. The final request is
        // independently checked against the server's full template budget.
        int chars=fullTokens<=0?0:(int)Math.Min(text.Length,(long)text.Length*Math.Max(0,tokenBudget-128)/fullTokens);
        return Prepare(text,id,chars);
    }

    internal static Delivery PrepareEstimated(string text,Guid id,int tokenBudget,int fullTokens)
    {
        if(fullTokens<=tokenBudget)return new(text,text.Length,false);
        // The allocator already reserves 128 tokens per partial-result notice.
        long available=(long)Math.Max(0,tokenBudget)+128;int lo=0,hi=text.Length-1,best=0;
        while(lo<=hi)
        {
            int mid=lo+(hi-lo)/2;
            var candidate=Prepare(text,id,mid);
            if(TextTokenEstimate.Count(candidate.Text)<=available){best=mid;lo=mid+1;}
            else hi=mid-1;
        }
        return Prepare(text,id,best);
    }

    internal static string Page(string text,Guid id,int offset,int size)
    {
        if(offset<0||offset>text.Length)return "ERROR: offset_chars вне границ результата.";
        int end=(int)Math.Min(text.Length,(long)offset+Math.Max(size,1));
        if(end<text.Length&&end>offset&&char.IsHighSurrogate(text[end-1]))
            end=end==offset+1?end+1:end-1;
        return $"[result_id={id:D}; total_chars={text.Length}; offset_chars={offset}; returned_chars={end-offset}; "+
            $"complete={end==text.Length}; next_offset_chars={(end==text.Length?"none":end.ToString())}]\n"+text[offset..end];
    }
}
