using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Orfen;

static class ContextPolicyRealCheck
{
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length,Load;
        public ulong TotalPhysical,AvailablePhysical,TotalPageFile,AvailablePageFile,TotalVirtual,AvailableVirtual,AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    static long Available()
    {
        var m=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
        if(!GlobalMemoryStatusEx(ref m))throw new Exception("Memory query failed");
        return (long)(m.AvailablePhysical/1048576);
    }
    public static async Task Run()
    {
        string model=Environment.GetEnvironmentVariable("ORFEN_TEST_MODEL")??throw new Exception("Model required");
        string runtime=Environment.GetEnvironmentVariable("ORFEN_REAL_RUNTIME")??throw new Exception("Runtime required");
        string profiles=Environment.GetEnvironmentVariable("ORFEN_CONTEXT_PROFILE")??throw new Exception("Profile required");
        if(Process.GetProcessesByName("llama-server").Length!=0)throw new Exception("Another model server is running");
        string flag=Path.Combine(AppContext.BaseDirectory,"portable-profile.enabled");
        if(File.Exists(flag))throw new Exception("Test output already has a portable profile flag");
        File.WriteAllText(flag,"test");
        var engine=new HybridModelEngine(runtime);
        try
        {
            var store=JsonSerializer.Deserialize<ModelProfileStore>(File.ReadAllText(profiles))!;
            var profile=store.Get(model);
            long before=Available();
            var plan=await ContextPlanner.CreateAsync(model,profile,runtime);
            Console.WriteLine("PLAN "+JsonSerializer.Serialize(plan));
            Console.WriteLine("REASON "+plan.Selection);
            if(!plan.FitsBudget)throw new Exception("Automatic plan exceeds budget; refusing test launch");
            profile.ContextSize=plan.ContextSize;
            await engine.StartAsync(model,profile);
            string statePath=Path.Combine(OrfenData.ProfileRoot,"llama-process.json");
            using var state=JsonDocument.Parse(File.ReadAllText(statePath));
            int pid=state.RootElement.GetProperty("ProcessId").GetInt32(),port=state.RootElement.GetProperty("Port").GetInt32();
            using var server=Process.GetProcessById(pid);
            using var http=new HttpClient();using var props=JsonDocument.Parse(await http.GetStringAsync($"http://127.0.0.1:{port}/props"));
            int actual=props.RootElement.GetProperty("default_generation_settings").GetProperty("n_ctx").GetInt32();
            server.Refresh();
            Console.WriteLine("MEASURE "+JsonSerializer.Serialize(new{before_available_mib=before,after_available_mib=Available(),
                process_working_set_mib=server.WorkingSet64/1048576,process_private_mib=server.PrivateMemorySize64/1048576,
                actual_context=actual,planned_context=plan.ContextSize,pid}));
            if(actual!=plan.ContextSize)throw new Exception("Server context differs from plan");
        }
        finally{await engine.StopAsync();File.Delete(flag);}
    }
}
