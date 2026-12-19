using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Orfen;

public sealed record ContextPlan(int ContextSize,int ModelMaximum,long ModelMiB,long ContextMiB,long ComputeMiB,long ConservativeMiB,long RequiredMiB,long BudgetMiB,long AvailableMiB)
{
    public ContextMemoryPolicy Policy {get;init;}=new();
    public ContextSelection Selection {get;init;}=ContextSelection.Manual;
    public string SelectionReason=>Selection switch
    {
        ContextSelection.ModelMaximum=>AppText.Pick("Максимум GGUF помещается в бюджет.","The GGUF maximum fits the budget."),
        ContextSelection.BudgetSearch=>AppText.Pick("Выбран наибольший контекст в пределах бюджета.","Largest context within the budget."),
        ContextSelection.MinimumDoesNotFit=>AppText.Pick("Даже минимальный контекст превышает бюджет; использовано заданное значение.","Even the minimum exceeds the budget; using the configured value."),
        ContextSelection.ModelBelowMinimum=>AppText.Pick("Предел GGUF ниже минимального размера поиска; использовано заданное значение.","GGUF limit is below the search minimum; using the configured value."),
        ContextSelection.BudgetChanged=>AppText.Pick("Доступный бюджет изменился; использовано заданное значение.","Available budget changed; using the configured value."),
        _=>AppText.Pick("Задан вручную.","Manually configured.")
    };
    public string ModelPath {get;init;}="";
    public long FileBytes {get;init;}
    public int ShardCount {get;init;}
    public long FileMiB=>FileBytes/1048576+(FileBytes%1048576==0?0:1);
    public long WeightMiB=>Math.Max(ModelMiB,FileMiB);
    public long ReserveMiB=>RequiredMiB-ConservativeMiB;
    public bool FitsBudget=>RequiredMiB<=BudgetMiB;
    public double RequiredGiB=>RequiredMiB/1024d;
    public double BudgetGiB=>BudgetMiB/1024d;
    public string Describe()=>AppText.Pick(
        $"Размер файлов весов: {FileBytes:N0} байт ({FileBytes/1073741824d:F2} ГиБ, {ShardCount} файл(а))\n"+
        $"Оценка весов: {WeightMiB/1024d:F2} ГиБ; оценщик: {ModelMiB/1024d:F2} ГиБ\n"+
        $"Контекст: ~{ContextMiB/1024d:F2} ГиБ; вычислительные буферы: ~{ComputeMiB/1024d:F2} ГиБ\n"+
        $"Дополнительный запас: {ReserveMiB/1024d:F2} ГиБ\n"+
        $"Расчётная потребность с запасом: {RequiredGiB:F2} ГиБ\n"+
        $"Доступная RAM: {AvailableMiB/1024d:F2} ГиБ; бюджет: {BudgetGiB:F2} ГиБ\n"+
        $"Максимум GGUF: {ModelMaximum:N0} токенов. Контекст запуска: {ContextSize:N0} токенов.\n{SelectionReason}\nОценка может отличаться от фактического потребления.",
        $"Weight files: {FileBytes:N0} bytes ({FileBytes/1073741824d:F2} GiB, {ShardCount} files)\n"+
        $"Estimated weights: {WeightMiB/1024d:F2} GiB; estimator: {ModelMiB/1024d:F2} GiB\n"+
        $"Context: ~{ContextMiB/1024d:F2} GiB; compute buffers: ~{ComputeMiB/1024d:F2} GiB\n"+
        $"Additional reserve: {ReserveMiB/1024d:F2} GiB\n"+
        $"Estimated requirement with reserve: {RequiredGiB:F2} GiB\n"+
        $"Available RAM: {AvailableMiB/1024d:F2} GiB; budget: {BudgetGiB:F2} GiB\n"+
        $"GGUF maximum: {ModelMaximum:N0} tokens. Launch context: {ContextSize:N0} tokens.\n{SelectionReason}\nActual usage may differ.");
}

public enum ContextSelection { Manual, ModelMaximum, BudgetSearch, MinimumDoesNotFit, ModelBelowMinimum, BudgetChanged }

public static partial class ContextPlanner
{
    public const long AbsoluteBudgetMiB=48*1024;
    public const long WindowsReserveMiB=16*1024;
    public const long FixedSafetyMiB=1024;
    public const double SafetyFactor=1.15;
    const int Alignment=256;

    // Calculation only. The caller decides whether an over-budget plan may be launched.
    public static async Task<ContextPlan> CreateAsync(string modelPath,ModelProfile profile,string runtimeDirectory,CancellationToken token=default)
    {
        var files=GgufModelFiles.Resolve(modelPath);
        int maximum=files.ContextLimit;
        int minimum=AlignUp(Math.Max(4096,profile.MaxTokens+257));
        var policy=profile.MemoryPolicy??new();
        if(policy.Validate() is { } error)throw new ArgumentException(error,nameof(profile));
        var budget=GetBudget(policy);
        async Task<ContextPlan> Estimate(int context)
        {
            if(context<512||context>maximum)throw new InvalidOperationException(AppText.Pick(
                $"Контекст {context:N0} вне диапазона GGUF до {maximum:N0}.",
                $"Context {context:N0} is outside the GGUF limit of {maximum:N0}."));
            var e=await RunEstimatorAsync(files.FirstPath,profile,context,runtimeDirectory,token);
            return BuildPlan(files,context,e.ModelMiB,e.ContextMiB,e.ComputeMiB,budget.AvailableMiB,policy);
        }
        ContextPlan Refresh(ContextPlan p)
        {
            var now=GetBudget(policy);
            return p with{AvailableMiB=now.AvailableMiB,BudgetMiB=now.BudgetMiB};
        }
        if(!profile.AutomaticContext)return Refresh(await Estimate(profile.ContextSize));
        // If automatic selection cannot fit, present the user's explicitly configured context.
        async Task<ContextPlan> Requested(ContextSelection reason)=>Refresh(await Estimate(profile.ContextSize)) with{Selection=reason};
        if(maximum<minimum)return await Requested(ContextSelection.ModelBelowMinimum);
        var maxPlan=await Estimate(maximum);
        if(Refresh(maxPlan) is {FitsBudget:true} maxReady)return maxReady with{Selection=ContextSelection.ModelMaximum};
        var minPlan=await Estimate(minimum);
        if(!Refresh(minPlan).FitsBudget)return await Requested(ContextSelection.MinimumDoesNotFit);
        int low=minimum/Alignment,high=maximum/Alignment;
        var best=minPlan;
        while(low<=high)
        {
            token.ThrowIfCancellationRequested();
            int mid=(low+high)/2,candidate=mid*Alignment;
            if(candidate<=minimum){low=mid+1;continue;}
            var plan=await Estimate(candidate);
            if(Refresh(plan).FitsBudget){best=plan;low=mid+1;}else high=mid-1;
        }
        best=Refresh(best);
        return best.FitsBudget?best with{Selection=ContextSelection.BudgetSearch}:await Requested(ContextSelection.BudgetChanged);
    }

    public static ContextPlan BuildPlan(GgufModelFiles files,int context,long modelMiB,long contextMiB,long computeMiB,long availableMiB,ContextMemoryPolicy? policy=null)
    {
        policy??=new();
        if(policy.Validate()!=null)throw new ArgumentOutOfRangeException(nameof(policy));
        if(modelMiB<0||contextMiB<0||computeMiB<0||availableMiB<0)throw new ArgumentOutOfRangeException();
        long fileMiB=files.TotalBytes/1048576+(files.TotalBytes%1048576==0?0:1);
        long conservative=checked(Math.Max(modelMiB,fileMiB)+contextMiB+computeMiB);
        long required=checked((long)Math.Ceiling(conservative*(1+policy.SafetyPercent/100d))+policy.AdditionalGiB*1024L);
        long budget=CalculateBudget(availableMiB,policy);
        return new(context,files.ContextLimit,modelMiB,contextMiB,computeMiB,conservative,required,budget,availableMiB)
            {ModelPath=files.FirstPath,FileBytes=files.TotalBytes,ShardCount=files.Parts.Count,Policy=policy};
    }
    static async Task<(long ModelMiB,long ContextMiB,long ComputeMiB)> RunEstimatorAsync(string modelPath,ModelProfile profile,int context,string runtimeDirectory,CancellationToken token)
    {
        var exe=Path.Combine(runtimeDirectory,"llama-fit-params.exe");
        if(!File.Exists(exe))throw new FileNotFoundException(AppText.Pick("Не найден llama-fit-params.exe. Автоматический расчёт контекста недоступен.","llama-fit-params.exe not found. Automatic context calculation is unavailable."),exe);
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        void Arg(string value)=>start.ArgumentList.Add(value);
        Arg("--model");Arg(modelPath);Arg("--ctx-size");Arg(context.ToString(CultureInfo.InvariantCulture));Arg("--batch-size");Arg(profile.BatchSize.ToString(CultureInfo.InvariantCulture));Arg("--ubatch-size");Arg(profile.MicroBatchSize.ToString(CultureInfo.InvariantCulture));Arg("--fit-print");Arg("on");Arg("--log-colors");Arg("off");
        if(profile.LoadMode!="auto"){Arg("--load-mode");Arg(profile.LoadMode);}
        using var process=Process.Start(start)??throw new InvalidOperationException(AppText.Pick("Не удалось запустить llama-fit-params.exe.","Failed to start llama-fit-params.exe."));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var stdout=process.StandardOutput.ReadToEndAsync(timeout.Token);var stderr=process.StandardError.ReadToEndAsync(timeout.Token);
        try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException) when(token.IsCancellationRequested){try{process.Kill(true);}catch{}throw;}
        catch(OperationCanceledException){try{process.Kill(true);}catch{}throw new TimeoutException(AppText.Pick("Расчёт контекста не завершился за 30 секунд.","Context calculation did not finish within 30 seconds."));}
        var output=await stdout;var diagnostics=await stderr;
        if(process.ExitCode!=0){AppDiagnostics.Log($"context estimator failed ({process.ExitCode}): {diagnostics}");throw new InvalidOperationException(AppText.Pick($"Оценщик памяти завершился с ошибкой ({process.ExitCode}). Подробности записаны в журнал.",$"Memory estimator exited with error ({process.ExitCode}). Details were written to the log."));}
        var match=HostMemoryLine().Match(output);
        if(!match.Success){AppDiagnostics.Log($"unexpected context estimator output: stdout={output}; stderr={diagnostics}");throw new InvalidOperationException(AppText.Pick("Не удалось распознать результат llama-fit-params.exe. Формат вывода не соответствует установленной версии.","Failed to parse llama-fit-params.exe output. Output format does not match the installed version."));}
        return(long.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),long.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture),long.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture));
    }

    public static int ReadModelContext(string path)=>GgufModelFiles.Resolve(path).ContextLimit;
    public static long CalculateBudget(long availableMiB,ContextMemoryPolicy policy)
    {
        long usable=Math.Max(0,availableMiB-policy.ReserveGiB*1024L);
        return policy.MaximumGiB==0?usable:Math.Min(policy.MaximumGiB*1024L,usable);
    }
    static (long AvailableMiB,long BudgetMiB) GetBudget(ContextMemoryPolicy policy){var status=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};if(!GlobalMemoryStatusEx(ref status))throw new InvalidOperationException("Windows не сообщил доступный объём оперативной памяти.");var available=(long)(status.AvailablePhysical/1048576);return(available,CalculateBudget(available,policy));}
    static int AlignUp(int value)=>checked((value+Alignment-1)/Alignment*Alignment);
    [GeneratedRegex(@"(?m)^Host\s+(\d+)\s+(\d+)\s+(\d+)\s*$",RegexOptions.CultureInvariant)]private static partial Regex HostMemoryLine();
    [StructLayout(LayoutKind.Sequential)]struct MemoryStatus{public uint Length;public uint MemoryLoad;public ulong TotalPhysical;public ulong AvailablePhysical;public ulong TotalPageFile;public ulong AvailablePageFile;public ulong TotalVirtual;public ulong AvailableVirtual;public ulong AvailableExtendedVirtual;}
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
