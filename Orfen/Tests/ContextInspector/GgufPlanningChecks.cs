using System.Text;
using Orfen;

internal static class GgufPlanningChecks
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Header(string path,int? index=null,int count=1)
    {
        using var stream=File.Create(path);using var w=new BinaryWriter(stream,Encoding.UTF8);
        void Str(string s){var b=Encoding.UTF8.GetBytes(s);w.Write((ulong)b.Length);w.Write(b);}
        void Integer(string key,uint value){Str(key);w.Write((uint)4);w.Write(value);}
        w.Write(Encoding.ASCII.GetBytes("GGUF"));w.Write((uint)3);w.Write((ulong)0);
        w.Write((ulong)(index==null?2:4));
        Str("general.architecture");w.Write((uint)8);Str("test");
        Integer("test.context_length",32768);
        if(index!=null){Integer("split.no",(uint)index.Value);Integer("split.count",(uint)count);}
    }
    internal static async Task Run(string root)
    {
        string dir=Path.Combine(root,"gguf-planning");Directory.CreateDirectory(dir);
        string single=Path.Combine(dir,"single.gguf");Header(single);
        var one=GgufModelFiles.Resolve(single);
        Check(one.Parts.Count==1&&one.ContextLimit==32768&&one.TotalBytes==new FileInfo(single).Length,"Single GGUF");
        string Part(int i)=>Path.Combine(dir,$"model-{i:D5}-of-00003.gguf");
        for(int i=1;i<=3;i++)Header(Part(i),i-1,3);
        var split=GgufModelFiles.Resolve(Part(3));
        Check(split.FirstPath==Part(1)&&split.Parts.Count==3&&split.TotalBytes==Enumerable.Range(1,3).Sum(i=>new FileInfo(Part(i)).Length),"Split resolution");
        var plan=ContextPlanner.BuildPlan(split,16000,1,100,10,20000);
        Check(plan.FileBytes==split.TotalBytes&&plan.WeightMiB>=plan.FileMiB&&plan.ContextSize==16000&&plan.FitsBudget,"Plan accounting");
        Check(plan.LazyWeightReserveMiB==0&&plan.PeakWeightMiB==plan.WeightMiB,"Dense model estimate has no lazy-weight allowance when the estimator already covers the file.");
        const long moeFileBytes=18556686048;
        var moeFiles=split with{TotalBytes=moeFileBytes,ContextLimit=262144};
        long moeFileMiB=moeFileBytes/1048576+(moeFileBytes%1048576==0?0:1);
        var moeAt32k=ContextPlanner.BuildPlan(moeFiles,32768,4258,3072,324,51200);
        Check(moeAt32k.LazyWeightReserveMiB==moeFileMiB-4258&&moeAt32k.PeakWeightMiB==moeFileMiB*2-4258&&
            moeAt32k.ConservativeMiB==moeAt32k.PeakWeightMiB+3072+324&&moeAt32k.FitsBudget,
            "Peak plan reserves file-backed MoE weights that may become resident after the first request.");
        Task<ContextPlan> MoEEstimate(int context)=>Task.FromResult(ContextPlanner.BuildPlan(moeFiles,context,4258,context*3L/32,324,51200));
        var automaticMoe=await ContextPlanner.SelectAutomaticAsync(262144,4096,MoEEstimate);
        Check(automaticMoe.AutomaticContext&&automaticMoe.FitsBudget&&automaticMoe.ContextSize<262144&&
            automaticMoe.Selection==ContextSelection.BudgetSearch,
            "Auto must reduce a MoE model context when the potential peak residency exceeds the budget.");
        var legacyPolicy=new ContextMemoryPolicy{MaximumGiB=48,ReserveGiB=16,SafetyPercent=15};
        var large=ContextPlanner.BuildPlan(split with{TotalBytes=45L*1024*1024*1024},16000,100,453,332,70000,legacyPolicy);
        Check(!large.FitsBudget&&large.BudgetMiB==48*1024&&large.EstimatedMarginMiB>0,"Over budget");
        var experiment=new ContextMemoryPolicy{MaximumGiB=0,ReserveGiB=8,SafetyPercent=5,AdditionalGiB=1};
        var custom=ContextPlanner.BuildPlan(split,16000,100,100,10,20000,experiment);
        Check(custom.BudgetMiB==20000-8192&&custom.RequiredMiB==1245&&custom.Policy==experiment,"Custom memory policy");
        Check(ContextPlanner.CalculateBudget(100*1024,experiment)==92*1024,"Unlimited budget");
        Check(new ModelProfile().AutomaticContext&&new ContextMemoryPolicy()==(experiment with{ReserveGiB=2}),"Default automatic policy");
        Check(ContextPlanner.CalculateBudget(100*1024,new())==98*1024,"Default budget");
        Check(ContextPlanner.CalculateBudget(100*1024,legacyPolicy)==48*1024,"Configured cap");
        Check(ContextPlanner.CalculateBudget(4*1024,experiment)==0,"Reserve floor");
        var impossiblePolicy=new ContextMemoryPolicy{MaximumGiB=1,ReserveGiB=0,SafetyPercent=0,AdditionalGiB=0};
        Task<ContextPlan> ImpossibleEstimate(int context)=>Task.FromResult(ContextPlanner.BuildPlan(one,context,1200,context/32,100,2048,impossiblePolicy));
        var manualContextThatFits=ContextPlanner.BuildPlan(one,512,100,16,100,2048,impossiblePolicy) with{Selection=ContextSelection.Manual};
        var automaticNoFit=await ContextPlanner.SelectAutomaticAsync(32768,4096,ImpossibleEstimate);
        Check(manualContextThatFits.FitsBudget&&automaticNoFit.AutomaticContext&&automaticNoFit.Selection==ContextSelection.MinimumDoesNotFit&&
            automaticNoFit.ContextSize==4096&&automaticNoFit.ExceedsBudget&&!automaticNoFit.RequiresExplicitConfirmation&&
            !automaticNoFit.BudgetOverrideConfirmed,
            "Auto must reject its own unsafe minimum even when a smaller Manual context would fit.");
        var manualOverBudget=ContextPlanner.BuildPlan(one,32768,1200,1024,100,2048,impossiblePolicy) with{Selection=ContextSelection.Manual};
        Check(!manualOverBudget.AutomaticContext&&manualOverBudget.Selection==ContextSelection.Manual&&manualOverBudget.ExceedsBudget&&
            !manualOverBudget.BudgetOverrideConfirmed&&manualOverBudget.RequiresExplicitConfirmation,"Manual over-budget plan must retain the requested size and require an explicit decision.");
        var fittingPolicy=new ContextMemoryPolicy{MaximumGiB=0,ReserveGiB=0,SafetyPercent=0,AdditionalGiB=0};
        Task<ContextPlan> FittingEstimate(int context)=>Task.FromResult(ContextPlanner.BuildPlan(one,context,100,context/32,10,4096,fittingPolicy));
        var automaticFit=await ContextPlanner.SelectAutomaticAsync(32768,4096,FittingEstimate);
        Check(automaticFit.AutomaticContext&&automaticFit.Selection==ContextSelection.ModelMaximum&&automaticFit.FitsBudget&&
            !automaticFit.BudgetOverrideConfirmed,"Automatic selection should use the largest context that fits.");
        var profile=new ModelProfile{AutomaticContext=true,MemoryPolicy=experiment};
        Check(profile.Copy().MemoryPolicy==experiment&&profile.SameLoadSettings(profile.Copy()),"Policy copy");
        var savedManual=new ModelProfile{AutomaticContext=false,ContextSize=8192};
        var switchedToAuto=savedManual.Copy();switchedToAuto.ApplyContextMode(true,savedManual.ContextSize);
        var switchedBack=switchedToAuto.Copy();switchedBack.ApplyContextMode(false,switchedToAuto.ContextSize);
        var changedInactiveAutoContext=switchedToAuto.Copy();changedInactiveAutoContext.ContextSize=32768;
        var changedManual=savedManual.Copy();changedManual.ApplyContextMode(false,16384);
        var manualFromAuto=new ModelProfile{AutomaticContext=true,ContextSize=8192};manualFromAuto.ApplyContextMode(false,16384);
        Check(switchedToAuto.AutomaticContext&&switchedToAuto.ContextSize==8192&&switchedBack.ContextSize==8192&&
            !switchedToAuto.SameLoadSettings(switchedBack)&&switchedToAuto.SameLoadSettings(changedInactiveAutoContext)&&changedManual.ContextSize==16384&&
            !savedManual.SameLoadSettings(changedManual)&&manualFromAuto.ContextSize==16384,
            "Auto preserves the last manual value without treating it as a load-setting change; Manual applies edits from either mode.");
        var changed=profile.Copy();changed.MemoryPolicy=changed.MemoryPolicy with{ReserveGiB=9};
        Check(!profile.SameLoadSettings(changed)&&new ContextMemoryPolicy{SafetyPercent=-1}.Validate()!=null,"Policy validation");
        var standardArgs=ContextPlanner.BuildEstimatorArguments(single,new ModelProfile{ContextSize=16000},16000);
        int parallelArgument=standardArgs.ToList().IndexOf("--parallel");
        Check(standardArgs.Contains("--cache-type-k")&&standardArgs.Contains("f16")&&standardArgs.Contains("--cache-type-v")&&
            parallelArgument>=0&&parallelArgument+1<standardArgs.Count&&standardArgs[parallelArgument+1]=="4"&&
            !standardArgs.Contains("--flash-attn"),"F16 context planning uses F16/F16 and keeps runtime auto Flash Attention");
        var q8Profile=new ModelProfile{ContextSize=16000,KvCacheTypeK="q8_0",KvCacheTypeV="q8_0"};
        var q8Args=ContextPlanner.BuildEstimatorArguments(single,q8Profile,16000);
        Check(q8Args.Contains("--cache-type-k")&&q8Args.Contains("q8_0")&&q8Args.Contains("--cache-type-v")&&
            q8Args.Contains("--flash-attn")&&q8Args.Contains("on"),"Q8 context planning matches K/V format and Flash Attention");
        var estimateAttempts=new List<string>();
        var conservative=await ContextPlanner.EstimateWithConservativeFallbackAsync("q8_0","q8_0","on",
            (k,v,flash,token)=>
            {
                token.ThrowIfCancellationRequested();estimateAttempts.Add($"{k}/{v}/{flash}");
                if(k=="q8_0")throw new ContextEstimatorException("synthetic quantized estimator unavailable");
                return Task.FromResult(new ContextRuntimeEstimate(1200,1024,180,true));
            });
        Check(estimateAttempts.SequenceEqual(["q8_0/q8_0/on","f16/f16/on"])&&conservative.ConservativeKvFallback&&
            conservative.ContextMiB==1024,"Q8 estimator failure uses an explicit conservative F16 plan with FA on");
        var unavailableAttempts=new List<string>();
        var unavailableFallback=await ContextPlanner.EstimateWithConservativeFallbackAsync("q8_0","q8_0","on",
            (k,v,flash,token)=>
            {
                unavailableAttempts.Add($"{k}/{v}/{flash}");
                if(k=="q8_0")throw new FileNotFoundException("synthetic missing estimator");
                return Task.FromResult(new ContextRuntimeEstimate(1200,1024,180));
            });
        Check(unavailableAttempts.SequenceEqual(["q8_0/q8_0/on","f16/f16/on"])&&unavailableFallback.ConservativeKvFallback,
            "Q8 estimator absence also uses an explicitly marked conservative F16 plan");
        File.Delete(Part(2));bool rejected=false;
        try{GgufModelFiles.Resolve(Part(1));}catch(FileNotFoundException){rejected=true;}
        Check(rejected,"Missing shard accepted");
        Header(Part(2),0,3);rejected=false;
        try{GgufModelFiles.Resolve(Part(1));}catch(InvalidDataException){rejected=true;}
        Check(rejected,"Inconsistent shard accepted");
        string? runtime=Environment.GetEnvironmentVariable("ORFEN_GGUF_AUDIT_RUNTIME");
        if(runtime!=null)
        {
            foreach(string path in new[]{Environment.GetEnvironmentVariable("ORFEN_GGUF_AUDIT_MODEL")??throw new Exception("Model required"), Environment.GetEnvironmentVariable("ORFEN_GGUF_AUDIT_SHARD")??throw new Exception("Shard required")})
            {
                var files=GgufModelFiles.Resolve(path);
                var actual=await ContextPlanner.CreateAsync(path,new ModelProfile{AutomaticContext=false,ContextSize=16000},runtime);
                Check(actual.ModelPath==files.FirstPath&&actual.FileBytes==files.TotalBytes&&actual.ContextSize==16000,"Real GGUF plan");
                Console.WriteLine($"GGUF AUDIT: {Path.GetFileName(files.FirstPath)} files={files.Parts.Count} bytes={files.TotalBytes} estimator={actual.ModelMiB}+{actual.ContextMiB}+{actual.ComputeMiB} MiB required={actual.RequiredMiB} budget={actual.BudgetMiB} fits={actual.FitsBudget}");
            }
            var auto=await ContextPlanner.CreateAsync((Environment.GetEnvironmentVariable("ORFEN_GGUF_AUDIT_SHARD")??throw new Exception("Shard required")),
                new ModelProfile{AutomaticContext=true,ContextSize=16000},runtime);
            Check(auto.FitsBudget||auto.Selection==ContextSelection.MinimumDoesNotFit,
                "Auto must either fit its selected automatic size or report that even the minimum is unsafe.");
        }
        Console.WriteLine("PASS: GGUF shard resolution, validation and memory budget.");
    }
}
