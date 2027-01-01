using System.IO;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.Tweaks;

public sealed class PowerPlanTweak : Tweak
{
    public override string Id => "power-plan";
    public override TweakCategory Category => TweakCategory.Power;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Light;

    private static bool Laptop => SystemInfoService.Current.IsLaptop;
    private static Guid Template => Laptop ? PowerApi.HighPerformance : PowerApi.UltimateTemplate;

    public override string? Extra
    {
        get
        {
            try
            {
                return Loc.F("tweak.power-plan.extra", PowerApi.Name(PowerApi.GetActiveScheme()));
            }
            catch
            {
                return null;
            }
        }
    }

    public override bool IsApplied()
    {
        try
        {
            var active = PowerApi.GetActiveScheme();
            if (active == PowerApi.UltimateTemplate || active == PowerApi.HighPerformance) return true;
            if (Guid.TryParse(SettingsService.Current.PowerSchemeGuid, out var saved) && saved == active) return true;
            return LooksLikeTarget(PowerApi.Name(active));
        }
        catch
        {
            return false;
        }
    }

    protected override void Apply(ChangeContext context)
    {
        context.Session.ExportPowerPlan();
        var previous = PowerApi.GetActiveScheme();
        var target = FindOrCreate();
        context.AddUndo(new UndoAction { Type = "ActiveScheme", Scheme = previous.ToString() });
        PowerApi.SetActiveScheme(target);
        context.Note($"Power plan {previous} -> {target}");
    }

    private static Guid FindOrCreate()
    {
        var schemes = PowerApi.Schemes();
        if (schemes.Contains(Template)) return Template;
        if (Guid.TryParse(SettingsService.Current.PowerSchemeGuid, out var saved) && schemes.Contains(saved)) return saved;
        foreach (var scheme in schemes)
        {
            if (LooksLikeTarget(PowerApi.Name(scheme))) return scheme;
        }

        var created = PowerApi.Duplicate(Template);
        SettingsService.Current.PowerSchemeGuid = created.ToString();
        SettingsService.Save();
        return created;
    }

    private static bool LooksLikeTarget(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var template = PowerApi.Name(Template);
        return name.StartsWith("Ultimate Performance", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("High performance", StringComparison.OrdinalIgnoreCase) ||
               (template.Length > 0 && name.StartsWith(template, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class PowerSavingTweak : Tweak
{
    private static readonly (Guid Subgroup, Guid Setting)[] Settings =
    [
        (new("2a737441-1930-4402-8d77-b2bebba308a3"), new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226")),
        (new("501a4d13-42af-4429-9fd1-a8218c268e20"), new("ee12f906-d277-404b-b6da-e5fa1a576df5")),
        (new("0012ee47-9041-4b5d-9b77-535fba8b1442"), new("6738e2c4-e8a5-4a42-b16a-e040e769756e"))
    ];

    public override string Id => "power-saving";
    public override TweakCategory Category => TweakCategory.Power;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Balanced;

    public override bool IsApplied()
    {
        try
        {
            var active = PowerApi.GetActiveScheme();
            return Settings.All(s => PowerApi.ReadAc(active, s.Subgroup, s.Setting) is null or 0);
        }
        catch
        {
            return false;
        }
    }

    protected override void Apply(ChangeContext context)
    {
        context.Session.ExportPowerPlan();
        var active = PowerApi.GetActiveScheme();
        foreach (var (subgroup, setting) in Settings)
        {
            var previous = PowerApi.ReadAc(active, subgroup, setting);
            if (previous is null) continue;
            context.AddUndo(new UndoAction
            {
                Type = "PowerValue",
                Scheme = active.ToString(),
                Subgroup = subgroup.ToString(),
                Setting = setting.ToString(),
                Value = previous.Value
            });
            PowerApi.WriteAc(active, subgroup, setting, 0);
            context.Note($"Power setting {setting} {previous} -> 0");
        }

        PowerApi.SetActiveScheme(active);
    }
}

public sealed class HibernationTweak : Tweak
{
    public override string Id => "hibernation";
    public override TweakCategory Category => TweakCategory.Power;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Maximum;

    public override string? Extra
    {
        get
        {
            var size = HiberfilSize();
            return size > 0 ? Loc.F("tweak.hibernation.extra", Format.Size(size)) : null;
        }
    }

    public override string? UnavailableReason(SystemInfo info) => info.IsLaptop ? Loc.T("unavail.laptop") : null;

    public override bool IsApplied() =>
        RegistryStore.ReadValue("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled") is int enabled && enabled == 0;

    protected override void Apply(ChangeContext context)
    {
        var code = CommandRunner.Run(CommandRunner.System32("powercfg.exe"), "/hibernate off", 60_000);
        context.AddUndo(new UndoAction { Type = "Command", File = CommandRunner.System32("powercfg.exe"), Arguments = "/hibernate on" });
        context.Note($"powercfg /hibernate off exit {code}");
    }

    private static long HiberfilSize()
    {
        try
        {
            return new DirectoryInfo(AppInfo.SystemDrive)
                .EnumerateFiles("hiberfil.sys", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true })
                .FirstOrDefault()?.Length ?? 0;
        }
        catch
        {
            return 0;
        }
    }
}
