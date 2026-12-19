using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Orfen;

internal sealed record AgentResourceSample(DateTimeOffset Time,long? ModelWorkingSetBytes,long? AvailablePhysicalBytes,long? TotalPhysicalBytes,TimeSpan? ModelCpu,ulong? ReadTransferBytes,ulong? WriteTransferBytes)
{
    internal long? ModelPrivateBytes {get;init;}
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus { public uint Length,Load;public ulong TotalPhysical,AvailablePhysical,TotalPageFile,AvailablePageFile,TotalVirtual,AvailableVirtual,AvailableExtended; }
    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters { public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes; }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetProcessIoCounters(IntPtr process,out IoCounters counters);
    internal static AgentResourceSample Capture(Process? process)
    {
        long? working=null,available=null,total=null,priv=null;TimeSpan? cpu=null;ulong? read=null,write=null;
        if(OperatingSystem.IsWindows())
        {
            var memory=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
            if(GlobalMemoryStatusEx(ref memory)){available=(long)memory.AvailablePhysical;total=(long)memory.TotalPhysical;}
        }
        try
        {
            if(process!=null&&!process.HasExited)
            {
                process.Refresh();working=process.WorkingSet64;priv=process.PrivateMemorySize64;cpu=process.TotalProcessorTime;
                if(OperatingSystem.IsWindows()&&GetProcessIoCounters(process.Handle,out var io)){read=io.ReadBytes;write=io.WriteBytes;}
            }
        }
        catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
        return new(DateTimeOffset.UtcNow,working,available,total,cpu,read,write){ModelPrivateBytes=priv};
    }
    internal static object Difference(AgentResourceSample before,AgentResourceSample after)
    {
        double seconds=(after.Time-before.Time).TotalSeconds;
        double? cpu=before.ModelCpu is { } a&&after.ModelCpu is { } b&&seconds>0?(b-a).TotalSeconds/seconds*100/Environment.ProcessorCount:null;
        return new{before,after,model_cpu_percent_of_machine=cpu,
            read_transfer_bytes=before.ReadTransferBytes is { } r1&&after.ReadTransferBytes is { } r2&&r2>=r1?(ulong?)(r2-r1):null,
            write_transfer_bytes=before.WriteTransferBytes is { } w1&&after.WriteTransferBytes is { } w2&&w2>=w1?(ulong?)(w2-w1):null,
            io_note="Process I/O includes cached I/O; physical disk activity is unavailable."};
    }
}
