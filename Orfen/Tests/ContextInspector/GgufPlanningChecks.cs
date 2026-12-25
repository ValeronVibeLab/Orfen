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
        var automaticFallback=await ContextPlanner.SelectAutomaticAsync(32768,4096,32768,ImpossibleEstimate);
        Check(automaticFallback.AutomaticContext&&automaticFallback.Selection==ContextSelection.MinimumDoesNotFit&&
            automaticFallback.ContextSize==32768&&automaticFallback.ExceedsBudget&&!automaticFallback.BudgetOverrideConfirmed,
            "Automatic selection must surface an over-budget proposal without confirming it.");
        var acceptedFallback=automaticFallback with{BudgetOverrideConfirmed=true};
        Check(acceptedFallback.AutomaticContext&&acceptedFallback.ExceedsBudget&&acceptedFallback.BudgetOverrideConfirmed,
            "A user-confirmed automatic fallback must retain distinct mode and budget state.");
        Task<ContextPlan> MinimumAndMaximumDoNotFitButRequestedDoes(int context)
        {
            long weights=context==512?100:1200;
            return Task.FromResult(ContextPlanner.BuildPlan(one,context,weights,context/32,100,2048,impossiblePolicy));
        }
        var fallbackWithinBudget=await ContextPlanner.SelectAutomaticAsync(8192,4096,512,MinimumAndMaximumDoNotFitButRequestedDoes);
        Check(fallbackWithinBudget.AutomaticContext&&fallbackWithinBudget.Selection==ContextSelection.MinimumDoesNotFit&&
            fallbackWithinBudget.FitsBudget&&fallbackWithinBudget.RequiresExplicitConfirmation&&!fallbackWithinBudget.AutomaticFallbackConfirmed,
            "An in-budget configured size must still require confirmation when automatic selection cannot fit its minimum.");
        var confirmedFallbackWithinBudget=fallbackWithinBudget with{AutomaticFallbackConfirmed=true};
        Check(confirmedFallbackWithinBudget.FitsBudget&&confirmedFallbackWithinBudget.AutomaticFallbackConfirmed&&
            !confirmedFallbackWithinBudget.BudgetOverrideConfirmed,"Automatic fallback confirmation must remain distinct from budget override.");
        var manualOverBudget=ContextPlanner.BuildPlan(one,32768,1200,1024,100,2048,impossiblePolicy) with{Selection=ContextSelection.Manual};
        Check(!manualOverBudget.AutomaticContext&&manualOverBudget.Selection==ContextSelection.Manual&&manualOverBudget.ExceedsBudget&&
            !manualOverBudget.BudgetOverrideConfirmed,"Manual over-budget plan state.");
        var fittingPolicy=new ContextMemoryPolicy{MaximumGiB=0,ReserveGiB=0,SafetyPercent=0,AdditionalGiB=0};
        Task<ContextPlan> FittingEstimate(int context)=>Task.FromResult(ContextPlanner.BuildPlan(one,context,100,context/32,10,4096,fittingPolicy));
        var automaticFit=await ContextPlanner.SelectAutomaticAsync(32768,4096,8192,FittingEstimate);
        Check(automaticFit.AutomaticContext&&automaticFit.Selection==ContextSelection.ModelMaximum&&automaticFit.FitsBudget&&
            !automaticFit.BudgetOverrideConfirmed,"Automatic selection should use the largest context that fits.");
        var profile=new ModelProfile{AutomaticContext=true,MemoryPolicy=experiment};
        Check(profile.Copy().MemoryPolicy==experiment&&profile.SameLoadSettings(profile.Copy()),"Policy copy");
        var changed=profile.Copy();changed.MemoryPolicy=changed.MemoryPolicy with{ReserveGiB=9};
        Check(!profile.SameLoadSettings(changed)&&new ContextMemoryPolicy{SafetyPercent=-1}.Validate()!=null,"Policy validation");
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
            Check(auto.FitsBudget||auto.ContextSize==16000,"Unsafe automatic plan must use configured context");
        }
        Console.WriteLine("PASS: GGUF shard resolution, validation and memory budget.");
    }
}
