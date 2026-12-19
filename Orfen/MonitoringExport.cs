using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Orfen;

internal static class MonitoringExport
{
    internal static (string Markdown,string Json) Build(TaskMetrics m,bool includeSnapshots)
    {
        var safe=m with{Models=m.Models.Select(x=>x with{Snapshot=null}).ToList()};
        var snapshots=new List<object>();
        if(includeSnapshots)foreach(var model in m.Models)
        {
            if(model.Snapshot==null)continue;
            foreach(string name in new[]{"request.json","response.json"})
                try
                {
                    string path=Path.Combine(model.Snapshot,name);
                    if(File.Exists(path))snapshots.Add(new{model_id=model.Id,type=name,data=JsonNode.Parse(File.ReadAllText(path))});
                }catch{}
        }
        var (node,_)=ContextInspector.Sanitize(new{format_version=1,metrics=safe,snapshots=includeSnapshots?snapshots:null,
            unavailable="Null means unavailable. Resource peaks are sampled; KV reuse is not KV occupancy. Intervals may overlap."});
        string json=node!.ToJsonString(ContextInspector.Options);
        // Build text from the sanitized representation, including all task-level
        // metrics and operation timings, without requiring the raw snapshots.
        var data=node["metrics"]!;
        var text=new StringBuilder("# Orfen — task performance\n\n");
        text.AppendLine($"- Task: {data["TaskId"]}").AppendLine($"- Model: {data["Model"]}")
            .AppendLine($"- Status: {data["Status"]}").AppendLine($"- Duration (ms): {data["DurationMs"]}")
            .AppendLine($"- Input / output: {data["InputSum"]} / {data["OutputSum"]}")
            .AppendLine($"- Peak input / window: {data["PeakInput"]} / {data["Window"]}")
            .AppendLine($"- Prefill / decode (ms): {data["PrefillMs"]} / {data["DecodeMs"]}")
            .AppendLine($"- KV reuse, all / excluding first (%): {data["CacheRateAll"]} / {data["CacheRateAfterFirst"]}")
            .AppendLine($"- Decode tok/s: {data["DecodeSpeed"]}")
            .AppendLine($"- Dropped events: {data["Dropped"]}").AppendLine()
            .AppendLine("## Model requests").AppendLine()
            .AppendLine("| Phase | Input | Cached | Processed | Output | Prefill ms | Decode ms | HTTP ms |")
            .AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach(var r in data["Models"]!.AsArray())
        {
            var t=r?["Timing"];
            string V(string key)=>t?[key]?.ToString()??"—";
            text.AppendLine($"| {r?["Phase"]} | {V("Input")} | {V("Cached")} | {V("Processed")} | {V("Output")} | {V("PrefillMs")} | {V("DecodeMs")} | {r?["HttpMs"]} |");
        }
        text.AppendLine().AppendLine("## Tools").AppendLine();
        foreach(var t in data["Tools"]!.AsArray())text.AppendLine($"- {t?["Name"]}: {t?["Status"]}, execution {t?["ExecutionMs"]} ms, preparation {t?["PreparationMs"]} ms, approval {t?["ApprovalMs"]} ms, delivery {t?["DeliveryMs"]} ms, execution exact {t?["ExecutionExact"]}, partial {t?["Partial"]}");
        text.AppendLine().AppendLine("## Resources").AppendLine()
            .AppendLine("Peaks are sampled every 2 seconds. Null means unavailable. Process I/O is not physical disk I/O.")
            .AppendLine($"Samples: {data["Resources"]!.AsArray().Count}")
            .AppendLine($"Observed model working set peak: {m.Resources.Select(r=>r.ModelWorking).Max()?.ToString()??"—"} bytes")
            .AppendLine().AppendLine("## Configuration and phases").AppendLine()
            .AppendLine("```json").AppendLine(new JsonObject{["Configuration"]=data["Configuration"]?.DeepClone(),["Phases"]=data["Phases"]?.DeepClone()}.ToJsonString(ContextInspector.Options)).AppendLine("```")
            .AppendLine().AppendLine("Missing values are unavailable. HTTP, prefill and decode intervals overlap.");
        if(includeSnapshots)text.AppendLine().AppendLine("Raw snapshots are included in the companion JSON.");
        return(text.ToString(),json);
    }
    internal static void Save(TaskMetrics m,string file,bool includeSnapshots)
    {
        var (md,json)=Build(m,includeSnapshots);
        string stem=Path.Combine(Path.GetDirectoryName(file)??"",Path.GetFileNameWithoutExtension(file));
        File.WriteAllText(stem+".md",md,new UTF8Encoding(false));
        File.WriteAllText(stem+".json",json,new UTF8Encoding(false));
    }
}
