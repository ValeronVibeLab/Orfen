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
    public string KvCacheTypeK {get;init;}="f16";
    public string KvCacheTypeV {get;init;}="f16";
    public string FlashAttentionMode {get;init;}="auto";
    public bool ConservativeKvEstimate {get;init;}
    public ContextSelection Selection {get;init;}=ContextSelection.Manual;
    public bool AutomaticContext {get;init;}
    public bool BudgetOverrideConfirmed {get;init;}
    public bool ExceedsBudget=>!FitsBudget;
    public bool RequiresExplicitConfirmation=>!AutomaticContext&&ExceedsBudget&&!BudgetOverrideConfirmed;
    public string SelectionReason=>Selection switch
    {
        ContextSelection.ModelMaximum=>AppText.Pick("Максимум GGUF помещается в бюджет.","The GGUF maximum fits the budget."),
        ContextSelection.BudgetSearch=>AppText.Pick("Выбран наибольший контекст в пределах бюджета.","Largest context within the budget."),
        ContextSelection.MinimumDoesNotFit=>AppText.Pick("Даже минимальный автоматический контекст превышает безопасный бюджет.","Even the minimum automatic context exceeds the safe budget."),
        _=>AppText.Pick("Задан вручную.","Manually configured.")
    };
    public string ModelPath {get;init;}="";
    public long FileBytes {get;init;}
    public int ShardCount {get;init;}
    public long FileMiB=>FileBytes/1048576+(FileBytes%1048576==0?0:1);
    public long WeightMiB=>Math.Max(ModelMiB,FileMiB);
    public long LazyWeightReserveMiB=>Math.Max(0,FileMiB-ModelMiB);
    public long PeakWeightMiB=>checked(WeightMiB+LazyWeightReserveMiB);
    public long EstimatedMarginMiB=>RequiredMiB-ConservativeMiB;
    public bool FitsBudget=>RequiredMiB<=BudgetMiB;
    public double RequiredGiB=>RequiredMiB/1024d;
    public double BudgetGiB=>BudgetMiB/1024d;
    public string Describe()=>AppText.Pick(
        $"Размер файлов весов: {FileBytes:N0} байт ({FileBytes/1073741824d:F2} ГиБ, {ShardCount} файл(а))\n"+
        $"Оценка весов: {WeightMiB/1024d:F2} ГиБ; оценщик: {ModelMiB/1024d:F2} ГиБ\n"+
        $"Резерв на подгрузку лениво отображаемых весов: {LazyWeightReserveMiB/1024d:F2} ГиБ\n"+
        $"KV-кэш: K={KvCacheTypeK}, V={KvCacheTypeV}; Flash Attention={FlashAttentionMode}\n"+
        $"Контекст (оценка): ~{ContextMiB/1024d:F2} ГиБ; вычислительные буферы: ~{ComputeMiB/1024d:F2} ГиБ\n"+
        (ConservativeKvEstimate?"Для планирования использована консервативная оценка F16/F16 с Flash Attention ON; runtime сохранит выбранный формат.\n":"")+
        $"Расчётный запас: {EstimatedMarginMiB/1024d:F2} ГиБ\n"+
        $"Расчётная потребность с запасом: {RequiredGiB:F2} ГиБ\n"+
        $"Доступная RAM: {AvailableMiB/1024d:F2} ГиБ; бюджет: {BudgetGiB:F2} ГиБ\n"+
        $"Режим: {(AutomaticContext?"автоматический":"ручной")}; превышение бюджета: {(ExceedsBudget?"да":"нет")}; переопределение бюджета подтверждено: {(BudgetOverrideConfirmed?"да":"нет")}\n"+
        $"Максимум GGUF: {ModelMaximum:N0} токенов. Контекст запуска: {ContextSize:N0} токенов.\n{SelectionReason}\nОценка может отличаться от фактического потребления.",
        $"Weight files: {FileBytes:N0} bytes ({FileBytes/1073741824d:F2} GiB, {ShardCount} files)\n"+
        $"Estimated weights: {WeightMiB/1024d:F2} GiB; estimator: {ModelMiB/1024d:F2} GiB\n"+
        $"Lazy-mapped weight residency reserve: {LazyWeightReserveMiB/1024d:F2} GiB\n"+
        $"KV cache: K={KvCacheTypeK}, V={KvCacheTypeV}; Flash Attention={FlashAttentionMode}\n"+
        $"Context estimate: ~{ContextMiB/1024d:F2} GiB; compute buffers: ~{ComputeMiB/1024d:F2} GiB\n"+
        (ConservativeKvEstimate?"Planning used a conservative F16/F16 estimate with Flash Attention ON; runtime will keep the selected format.\n":"")+
        $"Estimated safety margin: {EstimatedMarginMiB/1024d:F2} GiB\n"+
        $"Estimated requirement with reserve: {RequiredGiB:F2} GiB\n"+
        $"Available RAM: {AvailableMiB/1024d:F2} GiB; budget: {BudgetGiB:F2} GiB\n"+
        $"Mode: {(AutomaticContext?"automatic":"manual")}; over budget: {(ExceedsBudget?"yes":"no")}; budget override confirmed: {(BudgetOverrideConfirmed?"yes":"no")}\n"+
        $"GGUF maximum: {ModelMaximum:N0} tokens. Launch context: {ContextSize:N0} tokens.\n{SelectionReason}\nActual usage may differ.");
}

public enum ContextSelection { Manual, ModelMaximum, BudgetSearch, MinimumDoesNotFit }

internal sealed record ContextRuntimeEstimate(long ModelMiB,long ContextMiB,long ComputeMiB,bool ConservativeKvFallback=false);
internal sealed class ContextEstimatorException(string message):InvalidOperationException(message);

public static partial class ContextPlanner
{
    const int Alignment=256;

    // Calculation only. The caller decides whether an over-budget plan may be launched.
    public static async Task<ContextPlan> CreateAsync(string modelPath,ModelProfile profile,string runtimeDirectory,CancellationToken token=default)
    {
        var files=GgufModelFiles.Resolve(modelPath);
        int maximum=files.ContextLimit;
        int minimum=AlignUp(4096);
        var policy=profile.MemoryPolicy??new();
        if(policy.Validate() is { } error)throw new ArgumentException(error,nameof(profile));
        var budget=GetBudget(policy);
        async Task<ContextPlan> Estimate(int context)
        {
            if(context<512||context>maximum)throw new InvalidOperationException(AppText.Pick(
                $"Контекст {context:N0} вне диапазона GGUF до {maximum:N0}.",
                $"Context {context:N0} is outside the GGUF limit of {maximum:N0}."));
            var e=await EstimateWithConservativeFallbackAsync(profile.KvCacheTypeK,profile.KvCacheTypeV,profile.FlashAttentionMode,
                (k,v,flash,ct)=>RunEstimatorAsync(files.FirstPath,profile,context,runtimeDirectory,k,v,flash,ct),token);
            return BuildPlan(files,context,e.ModelMiB,e.ContextMiB,e.ComputeMiB,budget.AvailableMiB,policy) with
            {
                AutomaticContext=profile.AutomaticContext,
                KvCacheTypeK=profile.KvCacheTypeK,
                KvCacheTypeV=profile.KvCacheTypeV,
                FlashAttentionMode=profile.FlashAttentionMode,
                ConservativeKvEstimate=e.ConservativeKvFallback
            };
        }
        ContextPlan Refresh(ContextPlan p)
        {
            var now=GetBudget(policy);
            return p with{AvailableMiB=now.AvailableMiB,BudgetMiB=now.BudgetMiB};
        }
        if(!profile.AutomaticContext)return Refresh(await Estimate(profile.ContextSize)) with{Selection=ContextSelection.Manual,AutomaticContext=false};
        return await SelectAutomaticAsync(maximum,minimum,Estimate,Refresh,token);
    }

    public static async Task<ContextPlan> SelectAutomaticAsync(int maximum,int minimum,
        Func<int,Task<ContextPlan>> estimate,Func<ContextPlan,ContextPlan>? refresh=null,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(estimate);refresh??=(plan=>plan);
        if(maximum<512)throw new ArgumentOutOfRangeException(nameof(maximum));
        minimum=Math.Clamp(minimum,512,maximum);
        var maxPlan=refresh(await estimate(maximum));
        if(maxPlan.FitsBudget)return maxPlan with{Selection=ContextSelection.ModelMaximum,AutomaticContext=true,BudgetOverrideConfirmed=false};
        int firstCandidate=minimum==maximum?maximum:AlignUp(minimum);
        if(firstCandidate>maximum)firstCandidate=maximum;
        var minPlan=refresh(await estimate(firstCandidate));
        if(!minPlan.FitsBudget)return minPlan with{Selection=ContextSelection.MinimumDoesNotFit,AutomaticContext=true,BudgetOverrideConfirmed=false};
        int low=(firstCandidate+Alignment-1)/Alignment,high=maximum/Alignment;
        var best=minPlan;
        while(low<=high)
        {
            token.ThrowIfCancellationRequested();
            int mid=(low+high)/2,candidate=mid*Alignment;
            if(candidate<=minimum){low=mid+1;continue;}
            var plan=refresh(await estimate(candidate));
            if(plan.FitsBudget){best=plan;low=mid+1;}else high=mid-1;
        }
        best=refresh(best);
        if(best.FitsBudget)return best with{Selection=ContextSelection.BudgetSearch,AutomaticContext=true,BudgetOverrideConfirmed=false};
        minPlan=refresh(await estimate(firstCandidate));
        return minPlan with
        {
            Selection=minPlan.FitsBudget?ContextSelection.BudgetSearch:ContextSelection.MinimumDoesNotFit,
            AutomaticContext=true,
            BudgetOverrideConfirmed=false
        };
    }

    public static ContextPlan BuildPlan(GgufModelFiles files,int context,long modelMiB,long contextMiB,long computeMiB,long availableMiB,ContextMemoryPolicy? policy=null)
    {
        policy??=new();
        if(policy.Validate()!=null)throw new ArgumentOutOfRangeException(nameof(policy));
        if(modelMiB<0||contextMiB<0||computeMiB<0||availableMiB<0)throw new ArgumentOutOfRangeException();
        long fileMiB=files.TotalBytes/1048576+(files.TotalBytes%1048576==0?0:1);
        // llama-fit-params reports host-resident model buffers separately from model-lazy
        // weights. The latter can become resident as requests touch MoE experts. The file
        // size covers one complete mapped model; retain a second allowance for the lazy
        // portion so Auto budgets for the measured runtime peak instead of startup alone.
        long lazyWeightReserve=Math.Max(0,fileMiB-modelMiB);
        long conservative=checked(Math.Max(modelMiB,fileMiB)+lazyWeightReserve+contextMiB+computeMiB);
        long required=checked((long)Math.Ceiling(conservative*(1+policy.SafetyPercent/100d))+policy.AdditionalGiB*1024L);
        long budget=CalculateBudget(availableMiB,policy);
        return new(context,files.ContextLimit,modelMiB,contextMiB,computeMiB,conservative,required,budget,availableMiB)
            {ModelPath=files.FirstPath,FileBytes=files.TotalBytes,ShardCount=files.Parts.Count,Policy=policy};
    }
    internal static async Task<ContextRuntimeEstimate> EstimateWithConservativeFallbackAsync(string kvTypeK,string kvTypeV,string flashAttentionMode,
        Func<string,string,string,CancellationToken,Task<ContextRuntimeEstimate>> estimate,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(estimate);
        try{return await estimate(kvTypeK,kvTypeV,flashAttentionMode,token);}
        catch(Exception ex) when((ex is ContextEstimatorException or FileNotFoundException or TimeoutException or System.ComponentModel.Win32Exception)&&
            (!string.Equals(kvTypeK,"f16",StringComparison.OrdinalIgnoreCase)||
            !string.Equals(kvTypeV,"f16",StringComparison.OrdinalIgnoreCase)))
        {
            token.ThrowIfCancellationRequested();
            var conservative=await estimate("f16","f16","on",token);
            return conservative with{ConservativeKvFallback=true};
        }
    }

    internal static IReadOnlyList<string> BuildEstimatorArguments(string modelPath,ModelProfile profile,int context,bool forceFlashAttentionOn=false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if(profile.Validate() is { } error)throw new ArgumentException(error,nameof(profile));
        var estimateProfile=profile.Copy();estimateProfile.ContextSize=context;
        var args=new List<string>{"--model",modelPath};
        args.AddRange(LlamaServer.BuildProfileArguments(estimateProfile,forceFlashAttentionOn));
        args.AddRange(["--fit-print","on","--log-colors","off"]);
        return args;
    }

    static async Task<ContextRuntimeEstimate> RunEstimatorAsync(string modelPath,ModelProfile profile,int context,string runtimeDirectory,
        string cacheTypeK,string cacheTypeV,string flashAttentionMode,CancellationToken token)
    {
        var exe=Path.Combine(runtimeDirectory,"llama-fit-params.exe");
        if(!File.Exists(exe))throw new FileNotFoundException(AppText.Pick("Не найден llama-fit-params.exe. Автоматический расчёт контекста недоступен.","llama-fit-params.exe not found. Automatic context calculation is unavailable."),exe);
        var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        var estimateProfile=profile.Copy();estimateProfile.ContextSize=context;estimateProfile.KvCacheTypeK=cacheTypeK;estimateProfile.KvCacheTypeV=cacheTypeV;
        bool forceFlashAttentionOn=string.Equals(flashAttentionMode,"on",StringComparison.OrdinalIgnoreCase);
        foreach(var value in BuildEstimatorArguments(modelPath,estimateProfile,context,forceFlashAttentionOn))start.ArgumentList.Add(value);
        using var process=Process.Start(start)??throw new InvalidOperationException(AppText.Pick("Не удалось запустить llama-fit-params.exe.","Failed to start llama-fit-params.exe."));
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var stdout=process.StandardOutput.ReadToEndAsync(timeout.Token);var stderr=process.StandardError.ReadToEndAsync(timeout.Token);
        try{await process.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException) when(token.IsCancellationRequested){try{process.Kill(true);}catch{}throw;}
        catch(OperationCanceledException){try{process.Kill(true);}catch{}throw new TimeoutException(AppText.Pick("Расчёт контекста не завершился за 30 секунд.","Context calculation did not finish within 30 seconds."));}
        var output=await stdout;var diagnostics=await stderr;
        if(process.ExitCode!=0){AppDiagnostics.Log($"context estimator failed ({process.ExitCode}): {diagnostics}");throw new ContextEstimatorException(AppText.Pick($"Оценщик памяти завершился с ошибкой ({process.ExitCode}). Подробности записаны в журнал.",$"Memory estimator exited with error ({process.ExitCode}). Details were written to the log."));}
        var match=HostMemoryLine().Match(output);
        if(!match.Success){AppDiagnostics.Log($"unexpected context estimator output: stdout={output}; stderr={diagnostics}");throw new ContextEstimatorException(AppText.Pick("Не удалось распознать результат llama-fit-params.exe. Формат вывода не соответствует установленной версии.","Failed to parse llama-fit-params.exe output. Output format does not match the installed version."));}
        return new(long.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),long.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture),long.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture));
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
