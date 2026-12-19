using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Orfen;

internal sealed class SourceTextEdit
{
    readonly Encoding encoding;
    readonly byte[] preamble;
    public string Text {get;}
    SourceTextEdit(Encoding encoding,byte[] preamble,string text)
    {this.encoding=encoding;this.preamble=preamble;Text=text;}

    public static SourceTextEdit Read(string path)
    {
        var bytes=File.ReadAllBytes(path);
        Encoding encoding=new UTF8Encoding(false,true);
        int skip=0;
        // Check UTF-32 before UTF-16 because their BOMs overlap.
        foreach(var candidate in new Encoding[]{new UTF32Encoding(false,true,true),new UTF32Encoding(true,true,true),
            new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true),new UTF8Encoding(true,true)})
        {
            var bom=candidate.GetPreamble();
            if(bytes.AsSpan().StartsWith(bom)){encoding=candidate;skip=bom.Length;break;}
        }
        var text=encoding.GetString(bytes,skip,bytes.Length-skip);
        if(text.Contains('\0'))throw new InvalidOperationException("Unsupported text encoding or binary file; no changes made.");
        return new(encoding,bytes[..skip],text);
    }
    public void Write(string path,string text)
    {
        // Encode before opening the file so an encoding failure cannot truncate it.
        var body=encoding.GetBytes(text);
        var bytes=new byte[preamble.Length+body.Length];
        preamble.CopyTo(bytes,0);body.CopyTo(bytes,preamble.Length);
        File.WriteAllBytes(path,bytes);
    }
    public static List<(int Start,int ContentEnd,int End)> Lines(string text)
    {
        var lines=new List<(int,int,int)>();
        int start=0;
        for(int i=0;i<text.Length;i++)
        {
            if(text[i]!='\r'&&text[i]!='\n')continue;
            int contentEnd=i;
            if(text[i]=='\r'&&i+1<text.Length&&text[i+1]=='\n')i++;
            lines.Add((start,contentEnd,i+1));start=i+1;
        }
        if(start<text.Length)lines.Add((start,text.Length,text.Length));
        return lines;
    }
    static int LineAt(string text,int index)
    {
        int line=1;
        for(int i=0;i<index;i++)
            if(text[i]=='\n'||text[i]=='\r'&&(i+1>=index||text[i+1]!='\n'))line++;
        return line;
    }
    static string Whitespace(string text)
    {
        int crlf=Regex.Matches(text,"\r\n").Count;
        int lf=text.Count(c=>c=='\n')-crlf,cr=text.Count(c=>c=='\r')-crlf;
        int tabs=text.Count(c=>c=='\t'),spaces=text.Count(c=>c==' ');
        int blank=Regex.Matches(text,@"(?m)^[ \t]+(?=\r?$)").Count;
        return $"spaces={spaces}, tabs={tabs}, whitespace_only_lines={blank}, CRLF={crlf}, LF={lf}, CR={cr}";
    }
    static string Normalize(string text)=>Regex.Replace(text,@"\s+"," ").Trim();
    public static string Closest(string text,string expected)
    {
        var lines=Lines(text);
        var target=Normalize(expected);
        if(target.Length==0||lines.Count==0)return "No comparable non-whitespace fragment.";
        int count=Math.Max(1,Lines(expected).Count),best=-1,bestScore=0;
        for(int i=0;i<lines.Count;i++)
        {
            int end=lines[Math.Min(lines.Count-1,i+count-1)].ContentEnd;
            var candidate=Normalize(text[lines[i].Start..end]);
            int common=0;
            while(common<Math.Min(candidate.Length,target.Length)&&candidate[common]==target[common])common++;
            int score=candidate==target?int.MaxValue:common;
            if(score>bestScore){bestScore=score;best=i;}
            if(score==int.MaxValue)break;
        }
        if(best<0||bestScore<Math.Min(8,target.Length))return "No close fragment identified.";
        int finish=lines[Math.Min(lines.Count-1,best+count-1)].ContentEnd;
        var fragment=text[lines[best].Start..finish];
        bool clipped=fragment.Length>1600;
        if(clipped)fragment=fragment[..1600];
        return $"Closest candidate lines {best+1}-{Math.Min(lines.Count,best+count)} (diagnostic only{(clipped?", clipped":"")}):\n{fragment}\nActual: {Whitespace(fragment)}\nExpected: {Whitespace(expected)}";
    }
    public static (int Count,int First,List<int> Lines) Matches(string text,string expected)
    {
        int count=0,first=-1,index=0;var lines=new List<int>();
        while(index<=text.Length-expected.Length)
        {
            int found=text.IndexOf(expected,index,StringComparison.Ordinal);
            if(found<0)break;
            if(first<0)first=found;
            count++;if(lines.Count<30)lines.Add(LineAt(text,found));
            index=found+1;
        }
        return(count,first,lines);
    }
}
