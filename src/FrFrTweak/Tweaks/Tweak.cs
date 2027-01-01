using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.Tweaks;

public abstract class Tweak : IStep
{
    public abstract string Id { get; }
    public abstract TweakCategory Category { get; }
    public abstract RiskLevel Risk { get; }
    public abstract Preset Preset { get; }
    public virtual bool RequiresRestart => false;
    public virtual bool RequiresSignOut => false;
    protected virtual string TextKey => $"tweak.{Id}";

    public virtual string Title => Loc.T($"{TextKey}.title");
    public virtual string WhatItDoes => Loc.T($"{TextKey}.what");
    public virtual string Notice => Loc.T($"{TextKey}.notice");

    public virtual string? Extra =>
        RequiresRestart ? Loc.T("common.needsRestart") :
        RequiresSignOut ? Loc.T("common.needsSignOut") : null;

    public virtual string? UnavailableReason(SystemInfo info) => null;

    public abstract bool IsApplied();

    protected abstract void Apply(ChangeContext context);

    public Task<StepResult> RunAsync(StepContext context, CancellationToken token) => Task.Run(() =>
    {
        var record = context.Session.BeginRecord(Id, Title, "tweak", true);
        var change = new ChangeContext(context.Session, record);
        try
        {
            Apply(change);
            context.Session.Commit(record);
            return IsApplied()
                ? StepResult.Done(Loc.T("result.applied"))
                : StepResult.Partial(Loc.T("result.partial"));
        }
        catch (Exception ex)
        {
            context.Session.Log($"ERROR {Id}: {ex.Message}");
            if (record.Registry.Count > 0 || record.UndoActions.Count > 0) context.Session.Commit(record);
            return StepResult.Failed(ex.Message);
        }
    }, token);
}

public abstract class RegistryTweak : Tweak
{
    protected abstract IEnumerable<RegValue> Values { get; }

    public override bool IsApplied() => Values.All(RegistryStore.Matches);

    protected override void Apply(ChangeContext context)
    {
        foreach (var value in Values) context.Set(value);
    }
}

public static class TweakCatalog
{
    public static IReadOnlyList<Tweak> All { get; } =
    [
        new GameModeTweak(),
        new GameDvrTweak(),
        new GpuSchedulingTweak(),
        new MultimediaSchedulerTweak(),
        new CpuPriorityTweak(),
        new MouseAccelerationTweak(),
        new VisualEffectsTweak(),
        new TransparencyTweak(),
        new BackgroundAppsTweak(),
        new AdsTweak(),
        new TelemetryTweak(),
        new WebSearchTweak(),
        new ServiceTweak("DiagTrack", 4, Preset.Balanced),
        new ServiceTweak("dmwappushservice", 4, Preset.Balanced),
        new ServiceTweak("MapsBroker", 4, Preset.Balanced),
        new ServiceTweak("RetailDemo", 4, Preset.Balanced),
        new ServiceTweak("Fax", 4, Preset.Maximum),
        new ServiceTweak("WerSvc", 3, Preset.Balanced),
        new PowerPlanTweak(),
        new PowerSavingTweak(),
        new CoreParkingTweak(),
        new HibernationTweak(),
        new NagleTweak(),
        new OptionalServicesTweak("print", RiskLevel.Low, "Spooler"),
        new OptionalServicesTweak("bluetooth", RiskLevel.Low, "bthserv", "BTAGService"),
        new OptionalServicesTweak("xbox", RiskLevel.Low, "XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc"),
        new OptionalServicesTweak("search", RiskLevel.Low, "WSearch"),
        new OptionalServicesTweak("location", RiskLevel.Low, "lfsvc"),
        new TaskbarNewsTweak()
    ];
}
