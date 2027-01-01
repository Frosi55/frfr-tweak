using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.Tweaks;

public sealed class VisualEffectsTweak : RegistryTweak
{
    private const string Desktop = @"Control Panel\Desktop";
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public override string Id => "visual-effects";
    public override TweakCategory Category => TweakCategory.Windows;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Balanced;
    public override bool RequiresSignOut => true;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3),
        RegValue.Binary("HKCU", Desktop, "UserPreferencesMask", [0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00]),
        RegValue.Text("HKCU", Desktop, "FontSmoothing", "2"),
        RegValue.Text("HKCU", Desktop, "MenuShowDelay", "50"),
        RegValue.Text("HKCU", Desktop + @"\WindowMetrics", "MinAnimate", "0"),
        RegValue.Dword("HKCU", Advanced, "TaskbarAnimations", 0),
        RegValue.Dword("HKCU", Advanced, "ListviewAlphaSelect", 0),
        RegValue.Dword("HKCU", Advanced, "ListviewShadow", 0),
        RegValue.Dword("HKCU", Advanced, "IconsOnly", 0)
    ];
}

public sealed class TransparencyTweak : RegistryTweak
{
    public override string Id => "transparency";
    public override TweakCategory Category => TweakCategory.Windows;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Balanced;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)
    ];
}

public sealed class BackgroundAppsTweak : RegistryTweak
{
    public override string Id => "background-apps";
    public override TweakCategory Category => TweakCategory.Windows;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Balanced;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1),
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0)
    ];
}

public sealed class AdsTweak : RegistryTweak
{
    private const string Delivery = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    public override string Id => "ads";
    public override TweakCategory Category => TweakCategory.Windows;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Light;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
        RegValue.Dword("HKCU", Delivery, "SilentInstalledAppsEnabled", 0),
        RegValue.Dword("HKCU", Delivery, "SystemPaneSuggestionsEnabled", 0),
        RegValue.Dword("HKCU", Delivery, "SoftLandingEnabled", 0),
        RegValue.Dword("HKCU", Delivery, "SubscribedContent-338388Enabled", 0),
        RegValue.Dword("HKCU", Delivery, "SubscribedContent-338389Enabled", 0),
        RegValue.Dword("HKCU", Delivery, "SubscribedContent-353694Enabled", 0),
        RegValue.Dword("HKCU", Delivery, "SubscribedContent-353696Enabled", 0)
    ];
}

public sealed class TelemetryTweak : RegistryTweak
{
    public override string Id => "telemetry";
    public override TweakCategory Category => TweakCategory.Windows;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Balanced;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0)
    ];
}

public sealed class WebSearchTweak : RegistryTweak
{
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\Windows Search";
    public override string Id => "web-search";
    public override TweakCategory Category => TweakCategory.Windows;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Balanced;
    public override bool RequiresSignOut => true;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKLM", Policy, "AllowCortana", 0),
        RegValue.Dword("HKLM", Policy, "DisableWebSearch", 1),
        RegValue.Dword("HKLM", Policy, "ConnectedSearchUseWeb", 0),
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0),
        RegValue.Dword("HKCU", @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)
    ];
}

public sealed class ServiceTweak(string service, int start, Preset preset) : RegistryTweak
{
    private string KeyPath => $@"SYSTEM\CurrentControlSet\Services\{service}";
    public string ServiceName => service;
    public override string Id => $"svc-{service.ToLowerInvariant()}";
    protected override string TextKey => $"tweak.svc.{service}";
    public override TweakCategory Category => TweakCategory.Services;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => preset;

    public override string? Extra =>
        Loc.F("tweak.svc.extra", service, Loc.T(start == 4 ? "svc.disabled" : "svc.manual"));

    public override string? UnavailableReason(SystemInfo info) =>
        RegistryStore.KeyExists("HKLM", KeyPath) ? null : Loc.T("unavail.service");

    protected override IEnumerable<RegValue> Values => [RegValue.Dword("HKLM", KeyPath, "Start", start)];

    protected override void Apply(ChangeContext context)
    {
        var previous = RegistryStore.ReadValue("HKLM", KeyPath, "Start") as int?;
        base.Apply(context);
        if (start == 4) CommandRunner.Run(CommandRunner.System32("sc.exe"), $"stop {service}", 30_000);
        if (previous == 2)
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
