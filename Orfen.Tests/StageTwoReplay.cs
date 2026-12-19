using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Orfen;

static class StageTwoReplay
{
    public static void Run()
    {
        if(!OrfenData.IsPortable)throw new Exception("Isolated profile required");
        string source=Environment.GetEnvironmentVariable("ORFEN_REPLAY_SOURCE")??throw new Exception("Source required");
        string output=Environment.GetEnvironmentVariable("ORFEN_REPLAY_OUTPUT")??throw new Exception("Output required");
        Directory.CreateDirectory(output);
        ContextInspector.TestDirectory=Path.Combine(output,"snapshots");
        var folders=Directory.GetFiles(Path.Combine(source,"inspector"),"request.json",SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName).Where(p=>p!=null&&File.Exists(Path.Combine(p,"response.json")))
            .Take(4).ToArray();
        if(folders.Length!=4)throw new Exception("Four captured requests required");
        var data=folders.Select(p=>{
            JsonNode Read(string name)=>JsonNode.Parse(File.ReadAllText(Path.Combine(p!,name)))!["data"]!;
            var req=Read("request.json");var res=Read("response.json");var history=Read("history.json");
            return (Request:Encoding.UTF8.GetBytes(req["utf8_body"]!.GetValue<string>()),
                Response:Encoding.UTF8.GetBytes(res["utf8_body"]!.GetValue<string>()),
                History:history["history"]!.DeepClone(),Changes:history["changes"]!.DeepClone());
        }).ToArray();
        var rows=new List<object>();
        for(int round=-1;round<8;round++)
        foreach(bool detailed in round%2==0?new[]{false,true}:new[]{true,false})
        {
            var clock=Stopwatch.StartNew();
            using(var monitor=new TaskMonitor(Guid.NewGuid(),Guid.NewGuid(),"replay",32768,detailed,()=>AgentResourceSample.Capture(null)))
            {
                foreach(var sample in data)
                {
                    // Both paths serialize and parse the same captured HTTP payload.
                    using var request=JsonDocument.Parse(sample.Request);
                    var root=request.RootElement;
                    byte[] body=JsonSerializer.SerializeToUtf8Bytes(root,new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    ContextSnapshot? snap=detailed?new ContextSnapshot(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),1,sample.History,sample.Changes):null;
                    snap?.Request(body);
                    using var response=JsonDocument.Parse(sample.Response);
                    snap?.Response(sample.Response,200,0);
                    var timing=ServerTiming.Parse(response.RootElement);
                    var messages=root.GetProperty("messages").EnumerateArray().Select(e=>(object)e.Clone()).ToArray();
                    var tools=root.TryGetProperty("tools",out var ts)?ts.EnumerateArray().Select(e=>(object)e.Clone()).ToArray():[];
                    monitor.Model(new(Guid.NewGuid(),"replay",1,DateTimeOffset.UtcNow,0,32768,null,timing,null,null)
                        {Composition=detailed?TaskMonitor.Compose(messages,tools):null});
                }
                monitor.Finish("completed");
            }
            clock.Stop();
            if(round>=0)rows.Add(new{round,detailed,ms=clock.Elapsed.TotalMilliseconds});
        }
        File.WriteAllText(Path.Combine(output,"replay.json"),JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));
    }
}
