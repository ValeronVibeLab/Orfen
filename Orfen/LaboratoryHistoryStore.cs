using System.Security.Cryptography;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Orfen;

public sealed record LaboratoryHistoryLoadResult(IReadOnlyList<LaboratoryOperation> Operations,IReadOnlyList<string> Warnings);

public sealed class LaboratoryHistoryStore
{
    sealed class ProjectMetadata
    {
        public int Version { get; set; }=1;
        public Guid ProjectId { get; set; }=Guid.NewGuid();
        public string ProjectName { get; set; }=string.Empty;
        public string ProjectRoot { get; set; }=string.Empty;
    }

    static readonly JsonSerializerOptions JsonOptions=new(){PropertyNameCaseInsensitive=true};
    readonly object gate=new();
    long nextSequence=1;
    public Guid ProjectId { get; }
    public string HistoryDirectory { get; }
    public string OperationsPath=>Path.Combine(HistoryDirectory,"operations.jsonl");
    string DisplayCutoffPath=>Path.Combine(HistoryDirectory,"display-cutoff.txt");

    public Guid? ReadDisplayCutoff()
    {
        if(!File.Exists(DisplayCutoffPath))return null;
        return Guid.TryParse(File.ReadAllText(DisplayCutoffPath),out var id)?id:null;
    }

    public void HideDisplayedThrough(Guid operationId)
    {
        if(operationId==Guid.Empty)throw new ArgumentException("Operation ID is missing.",nameof(operationId));
        WriteAtomic(DisplayCutoffPath,operationId.ToString("D"));
    }

    public LaboratoryHistoryStore(string projectName,string projectRoot,string? historyBase=null)
    {
        var normalizedRoot=Path.GetFullPath(projectRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
        historyBase??=Path.Combine(OrfenData.ProfileRoot,"Laboratory","History");
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedRoot)))[..10];
        var safeName=string.Concat(projectName.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c));
        HistoryDirectory=Path.Combine(historyBase,$"{safeName}-{hash}");Directory.CreateDirectory(HistoryDirectory);
        var metadataPath=Path.Combine(HistoryDirectory,"project.json");ProjectMetadata metadata;
        try{metadata=File.Exists(metadataPath)?JsonSerializer.Deserialize<ProjectMetadata>(File.ReadAllText(metadataPath),JsonOptions)??new():new();}
        catch(Exception error){LaboratoryDiagnostics.Log($"laboratory project metadata read failed: {error.Message}");metadata=new();}
        if(metadata.ProjectId==Guid.Empty)metadata.ProjectId=Guid.NewGuid();metadata.ProjectName=projectName;metadata.ProjectRoot=normalizedRoot;ProjectId=metadata.ProjectId;
        try{WriteAtomic(metadataPath,JsonSerializer.Serialize(metadata,new JsonSerializerOptions{WriteIndented=true}));}
        catch(Exception error){LaboratoryDiagnostics.Log($"laboratory project metadata write failed: {error.Message}");}
    }

    public LaboratoryHistoryLoadResult Load()
    {
        var operations=new List<LaboratoryOperation>();var warnings=new List<string>();
        if(!File.Exists(OperationsPath))return new(operations,warnings);
        string[] lines;
        try{lines=File.ReadAllLines(OperationsPath,Encoding.UTF8);}
        catch(Exception error){warnings.Add(AppText.Pick($"Не удалось прочитать историю: {error.Message}",$"Failed to read history: {error.Message}"));LaboratoryDiagnostics.Log($"laboratory history read failed: {error}");return new(operations,warnings);}
        for(var index=0;index<lines.Length;index++)
        {
            if(string.IsNullOrWhiteSpace(lines[index]))continue;
            try
            {
                var operation=JsonSerializer.Deserialize<LaboratoryOperation>(lines[index],JsonOptions)??throw new JsonException("empty operation");
                if(operation.Id==Guid.Empty)operation.Id=Guid.NewGuid();if(operation.ProjectId==Guid.Empty)operation.ProjectId=ProjectId;if(operation.Sequence<=0)operation.Sequence=operations.Count==0?1:operations[^1].Sequence+1;
                operations.Add(operation);nextSequence=Math.Max(nextSequence,operation.Sequence+1);
            }
            catch(Exception error)
            {
                var message=AppText.Pick($"Повреждена строка истории {index+1}; остальные записи восстановлены.",$"Corrupted history line {index+1}; remaining entries were restored.");warnings.Add(message);LaboratoryDiagnostics.Log($"laboratory history line {index+1} ignored: {error.Message}");
                try{File.WriteAllText(Path.Combine(HistoryDirectory,$"corrupt-line-{DateTime.Now:yyyyMMdd-HHmmssfff}-{index+1}.txt"),lines[index],Encoding.UTF8);}catch{}
            }
        }
        return new(operations,warnings);
    }

    public void Append(LaboratoryOperation operation)
    {
        lock(gate)
        {
            if(operation.Id==Guid.Empty)operation.Id=Guid.NewGuid();operation.ProjectId=ProjectId;if(operation.Sequence<=0)operation.Sequence=nextSequence++;else nextSequence=Math.Max(nextSequence,operation.Sequence+1);if(operation.Time==default)operation.Time=DateTime.Now;
            var line=JsonSerializer.Serialize(operation,JsonOptions);
            Directory.CreateDirectory(HistoryDirectory);
            using var stream=new FileStream(OperationsPath,FileMode.Append,FileAccess.Write,FileShare.Read);
            using(var writer=new StreamWriter(stream,new UTF8Encoding(false),leaveOpen:true)){writer.WriteLine(line);writer.Flush();}
            stream.Flush(true);
        }
    }

    static void WriteAtomic(string path,string content)
    {
        var temporary=path+".tmp";File.WriteAllText(temporary,content,new UTF8Encoding(false));File.Move(temporary,path,true);
    }
}
