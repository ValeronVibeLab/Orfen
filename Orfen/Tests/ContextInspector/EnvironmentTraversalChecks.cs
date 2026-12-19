using System.Text.Json;
using Orfen;

internal static class EnvironmentTraversalChecks
{
    public static void Run(string root)
    {
        string ws=Path.Combine(root,"traversal");Directory.CreateDirectory(ws);
        foreach(string name in new[]{".venv",".venv312","custom-runtime","node_modules","src"})
        {
            string dir=Path.Combine(ws,name);Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"marker.py"),"unique_marker");
            if(name is ".venv312" or "custom-runtime")File.WriteAllText(Path.Combine(dir,"pyvenv.cfg"),"home = python");
        }
        for(int i=0;i<600;i++)File.WriteAllText(Path.Combine(ws,".venv312",$"package_{i:D3}.py"),"pass");
        var workspace=new LaboratoryWorkspace(ws,Path.Combine(root,"traversal-ops"));
        var tree=workspace.ListTree();
        if(tree.Any(x=>x.Contains("marker.py")&&!x.StartsWith("src")))throw new Exception("Environment traversed");
        string found=workspace.Execute("find_files",JsonSerializer.SerializeToElement(new{pattern="marker"})).Text;
        string searched=workspace.Execute("search_text",JsonSerializer.SerializeToElement(new{query="unique_marker"})).Text;
        if(found.Contains("custom-runtime")||searched.Contains("custom-runtime")||!found.Contains("src"))throw new Exception("Search exclusion failed");
        if(!workspace.ListTree("custom-runtime").Any(x=>x.Contains("marker.py")))throw new Exception("Explicit environment access failed");
        var legacy=Directory.GetFiles(Path.Combine(ws,".venv312")).Select(p=>Path.GetRelativePath(ws,p)).Take(600).ToArray();
        var filtered=tree.Where(x=>x.StartsWith(".venv312")).ToArray();
        Console.WriteLine($"PASS: Environment exclusion. Synthetic environment entries before={legacy.Length}, after={filtered.Length}; JSON chars before={JsonSerializer.Serialize(legacy).Length}, after={JsonSerializer.Serialize(filtered).Length}.");
    }
}
