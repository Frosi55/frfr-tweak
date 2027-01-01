using System.IO;
using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.Tweaks;

public sealed class CoreParkingTweak : Tweak
{
    private static readonly Guid Subgroup = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid MinCores = new("0cc5b647-c1df-4637-891a-dec35c318583");

    public override string Id => "core-parking";
    public override TweakCategory Category => TweakCategory.Power;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Balanced;

    public override string? UnavailableReason(SystemInfo info) => info.IsLaptop ? Loc.T("unavail.laptop.battery") : null;

    public override bool IsApplied()
    {
        try
        {
            return PowerApi.ReadAc(PowerApi.GetActiveScheme(), Subgroup, MinCores) is 100;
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
        var previous = PowerApi.ReadAc(active, Subgroup, MinCores) ?? 0;
        context.AddUndo(new UndoAction
        {
            Type = "PowerValue",
            Scheme = active.ToString(),
            Subgroup = Subgroup.ToString(),
            Setting = MinCores.ToString(),
            Value = previous
        });
        PowerApi.WriteAc(active, Subgroup, MinCores, 100);
        PowerApi.SetActiveScheme(active);
        context.Note($"Core parking min cores {previous} -> 100");
    }
}

public sealed class OptionalServicesTweak(string id, RiskLevel risk, params string[] services) : Tweak
{
    private static string KeyPath(string service) => $@"SYSTEM\CurrentControlSet\Services\{service}";
    private IEnumerable<string> Present => services.Where(s => RegistryStore.KeyExists("HKLM", KeyPath(s)));

    public override string Id => $"opt-{id}";
    protected override string TextKey => $"tweak.opt.{id}";
    public override TweakCategory Category => TweakCategory.Optional;
    public override RiskLevel Risk => risk;
    public override Preset Preset => Preset.Manual;
    public override string? Extra => string.Join(", ", services);

    public override string? UnavailableReason(SystemInfo info) => Present.Any() ? null : Loc.T("unavail.service");

    public override bool IsApplied()
    {
        var present = Present.ToList();
        return present.Count > 0 && present.All(s => RegistryStore.ReadValue("HKLM", KeyPath(s), "Start") is 4);
    }

    protected override void Apply(ChangeContext context)
    {
        foreach (var service in Present)
        {
            var previous = RegistryStore.ReadValue("HKLM", KeyPath(service), "Start") as int?;
            context.Set(RegValue.Dword("HKLM", KeyPath(service), "Start", 4));
            CommandRunner.Run(CommandRunner.System32("sc.exe"), $"stop {service}", 30_000);
            if (previous is 2 or 3)
            {
                context.AddUndo(new UndoAction
                {
                    Type = "Command",
                    File = CommandRunner.System32("sc.exe"),
                    Arguments = $"start {service}"
                });
            }
        }
    }
}

public sealed class TaskbarNewsTweak : RegistryTweak
{
    public override string Id => "opt-news";
    protected override string TextKey => "tweak.opt.news";
    public override TweakCategory Category => TweakCategory.Optional;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Manual;
    public override bool RequiresSignOut => true;

    public override string? UnavailableReason(SystemInfo info) =>
        info.OsBuild >= 22000 ? Loc.T("unavail.win10only") : null;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Feeds", "ShellFeedsTaskbarViewMode", 2)
    ];

}

public sealed class GameProfileTweak(string name, string exePath) : RegistryTweak
{
    private const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    private string ExeName => Path.GetFileName(exePath);

    public override string Id => $"game-{ExeName.ToLowerInvariant()}";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Manual;
    public override string Title => Loc.F("game.profile.title", name);
    public override string WhatItDoes => Loc.F("game.profile.what", name);
    public override string Notice => Loc.T("game.profile.notice");
    public override string? Extra => ExeName;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKLM", $@"{Ifeo}\{ExeName}\PerfOptions", "CpuPriorityClass", 3),
        RegValue.Text("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", exePath, "GpuPreference=2;"),
        RegValue.Text("HKCU", @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", exePath, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE")
    ];
}
