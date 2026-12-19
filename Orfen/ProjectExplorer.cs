using System.IO;
namespace Orfen;

internal sealed class ProjectExplorer(string root,Func<string,string?> exclusion,string workspaceRoot)
{
    internal sealed record Entry(string FullPath,bool Directory,string? Excluded);
    internal int Inspected {get;private set;}
    internal int Excluded {get;private set;}
    internal bool ScanLimited {get;private set;}
    const int ScanLimit=100_000;

    // Breadth first, with ordinal tie breaking, gives stable pages for an unchanged tree.
    internal IEnumerable<Entry> Entries(int depth)
    {
        var queue=new Queue<(string Path,int Depth)>();queue.Enqueue((root,0));
        while(queue.TryDequeue(out var item))
        {
            string[] children;
            try{children=Directory.GetFileSystemEntries(item.Path);Array.Sort(children,(a,b)=>{int c=StringComparer.OrdinalIgnoreCase.Compare(a,b);return c!=0?c:StringComparer.Ordinal.Compare(a,b);});}
            catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
            foreach(var path in children)
            {
                if(Inspected>=ScanLimit){ScanLimited=true;yield break;}
                Inspected++;
                FileAttributes attributes;try{attributes=File.GetAttributes(path);}catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                if((attributes&FileAttributes.ReparsePoint)!=0){Excluded++;continue;}
                bool directory=(attributes&FileAttributes.Directory)!=0;
                string? reason=directory?exclusion(path):null;
                if(reason!=null){Excluded++;LaboratoryDiagnostics.Log($"filesystem traversal excluded: {path}; reason={reason}");}
                yield return new(path,directory,reason);
                if(directory&&reason==null&&item.Depth+1<depth)queue.Enqueue((path,item.Depth+1));
            }
        }
    }

    internal object Page(IEnumerable<string> source,int offset,int limit)
    {
        var items=source.Skip(offset).Take(limit+1).ToArray();
        bool more=items.Length>limit;
        return new{base_directory=root,workspace_root=workspaceRoot,path_basis="workspace_root",
            items=items.Take(limit),offset,returned=Math.Min(items.Length,limit),
            has_more=more||ScanLimited,next_offset=more?offset+limit:(int?)null,
            scan_limited=ScanLimited,inspected=Inspected,excluded=Excluded,
            note=ScanLimited?"Scan limit reached; narrow the directory or filter.":null};
    }
}
