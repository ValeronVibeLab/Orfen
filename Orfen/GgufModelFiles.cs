using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Orfen;

public sealed record GgufModelFiles(string FirstPath, IReadOnlyList<string> Parts, long TotalBytes, int ContextLimit)
{
    public string? Architecture { get; init; }
    sealed record Header(string? Architecture, Dictionary<string,long> Integers);
    static readonly Regex SplitName=new(@"^(?<stem>.+)-(?<index>[0-9]{5})-of-(?<count>[0-9]{5})\.gguf$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    public static GgufModelFiles Resolve(string path)
    {
        path=Path.GetFullPath(path);
        if(!File.Exists(path))throw new FileNotFoundException("GGUF file not found.",path);
        var selected=ReadHeader(path);
        long count=selected.Integers.GetValueOrDefault("split.count",1);
        if(count<1||count>99999)throw new InvalidDataException("Invalid GGUF split.count.");
        var match=SplitName.Match(Path.GetFileName(path));
        var parts=new List<string>();
        if(count==1)
        {
            if(selected.Integers.GetValueOrDefault("split.no",0)!=0||
               (match.Success&&int.Parse(match.Groups["count"].Value)>1))
                throw new InvalidDataException("Inconsistent GGUF split metadata.");
            parts.Add(path);
        }
        else
        {
            if(!match.Success||int.Parse(match.Groups["count"].Value)!=count||
               !selected.Integers.TryGetValue("split.no",out var selectedIndex)||
               selectedIndex!=int.Parse(match.Groups["index"].Value)-1||selectedIndex<0||selectedIndex>=count)
                throw new InvalidDataException("GGUF shard filename and split metadata do not agree.");
            for(int i=0;i<count;i++)
            {
                string part=Path.Combine(Path.GetDirectoryName(path)!, $"{match.Groups["stem"].Value}-{i+1:D5}-of-{count:D5}.gguf");
                if(!File.Exists(part))throw new FileNotFoundException(
                    AppText.Pick("Отсутствует часть GGUF: ","Missing GGUF shard: ")+part,part);
                var header=ReadHeader(part);
                if(header.Integers.GetValueOrDefault("split.count",0)!=count||
                   header.Integers.GetValueOrDefault("split.no",-1)!=i)
                    throw new InvalidDataException("Inconsistent GGUF shard metadata: "+part);
                if(selected.Integers.TryGetValue("split.tensors.count",out var expected)&&
                   header.Integers.TryGetValue("split.tensors.count",out var actual)&&actual!=expected)
                    throw new InvalidDataException("Inconsistent GGUF tensor count: "+part);
                parts.Add(part);
            }
        }
        var first=ReadHeader(parts[0]);
        if(first.Architecture==null||!first.Integers.TryGetValue(first.Architecture+".context_length",out var context)||
           context<512||context>int.MaxValue)
            throw new InvalidDataException("GGUF is missing a valid model context length.");
        long bytes=0;
        foreach(string part in parts)bytes=checked(bytes+new FileInfo(part).Length);
        return new(parts[0],parts.AsReadOnly(),bytes,(int)context){Architecture=first.Architecture};
    }

    static Header ReadHeader(string path)
    {
        using var stream=File.OpenRead(path);
        using var reader=new BinaryReader(stream,Encoding.UTF8,false);
        if(Encoding.ASCII.GetString(reader.ReadBytes(4))!="GGUF")throw new InvalidDataException("Invalid GGUF header: "+path);
        uint version=reader.ReadUInt32();
        if(version is not (2 or 3))throw new InvalidDataException("Unsupported GGUF version: "+version);
        _=reader.ReadUInt64();ulong count=reader.ReadUInt64();
        if(count>(ulong)stream.Length/12)throw new InvalidDataException("Invalid GGUF metadata count.");
        string? architecture=null;var integers=new Dictionary<string,long>(StringComparer.Ordinal);
        for(ulong i=0;i<count;i++)
        {
            string key=ReadString(reader);uint type=reader.ReadUInt32();
            if(key=="general.architecture"&&type==8)architecture=ReadString(reader);
            else if((key.StartsWith("split.",StringComparison.Ordinal)||key.EndsWith(".context_length",StringComparison.Ordinal))&&
                    type is 0 or 1 or 2 or 3 or 4 or 5 or 10 or 11)
                integers[key]=ReadInteger(reader,type);
            else SkipValue(reader,type);
            if(stream.Position>stream.Length)throw new EndOfStreamException("Truncated GGUF metadata: "+path);
        }
        return new(architecture,integers);
    }
    static string ReadString(BinaryReader r)
    {
        ulong length=r.ReadUInt64();
        if(length>16*1024*1024)throw new InvalidDataException("Invalid GGUF string length.");
        byte[] bytes=r.ReadBytes((int)length);
        if(bytes.Length!=(int)length)throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }
    static long ReadInteger(BinaryReader r,uint type)=>type switch
    {
        0=>r.ReadByte(),1=>r.ReadSByte(),2=>r.ReadUInt16(),3=>r.ReadInt16(),
        4=>r.ReadUInt32(),5=>r.ReadInt32(),10=>checked((long)r.ReadUInt64()),11=>r.ReadInt64(),
        _=>throw new InvalidDataException("Invalid GGUF integer type.")
    };
    static void SkipValue(BinaryReader r,uint type)
    {
        int size=type switch{0 or 1 or 7=>1,2 or 3=>2,4 or 5 or 6=>4,10 or 11 or 12=>8,_=>0};
        if(size>0){r.BaseStream.Seek(size,SeekOrigin.Current);return;}
        if(type==8){r.BaseStream.Seek(checked((long)r.ReadUInt64()),SeekOrigin.Current);return;}
        if(type==9)
        {
            uint element=r.ReadUInt32();ulong count=r.ReadUInt64();
            if(count>(ulong)r.BaseStream.Length)throw new InvalidDataException("Invalid GGUF array length.");
            int width=element switch{0 or 1 or 7=>1,2 or 3=>2,4 or 5 or 6=>4,10 or 11 or 12=>8,_=>0};
            if(width>0)r.BaseStream.Seek(checked((long)count*width),SeekOrigin.Current);
            else for(ulong i=0;i<count;i++)SkipValue(r,element);
            return;
        }
        throw new InvalidDataException("Unknown GGUF metadata type: "+type);
    }
}
