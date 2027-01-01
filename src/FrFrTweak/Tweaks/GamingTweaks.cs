using FrFrTweak.Core;
using FrFrTweak.Localization;
using FrFrTweak.Services;

namespace FrFrTweak.Tweaks;

public sealed class GameModeTweak : RegistryTweak
{
    private const string Path = @"Software\Microsoft\GameBar";
    public override string Id => "game-mode";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Light;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", Path, "AutoGameModeEnabled", 1),
        RegValue.Dword("HKCU", Path, "AllowAutoGameMode", 1)
    ];
}

public sealed class GameDvrTweak : RegistryTweak
{
    public override string Id => "game-dvr";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Safe;
    public override Preset Preset => Preset.Light;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKCU", @"System\GameConfigStore", "GameDVR_Enabled", 0),
        RegValue.Dword("HKCU", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0),
        RegValue.Dword("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0)
    ];
}

public sealed class GpuSchedulingTweak : RegistryTweak
{
    public override string Id => "gpu-scheduling";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Balanced;
    public override bool RequiresRestart => true;

    public override string? UnavailableReason(SystemInfo info) =>
        info.OsBuild < 19041 ? Loc.T("unavail.osTooOld") :
        !info.HasDedicatedGpu ? Loc.T("unavail.gpu") : null;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)
    ];
}

public sealed class MultimediaSchedulerTweak : RegistryTweak
{
    private const string Profile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Games = Profile + @"\Tasks\Games";
    public override string Id => "multimedia";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Balanced;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKLM", Profile, "SystemResponsiveness", 10),
        RegValue.Dword("HKLM", Profile, "NetworkThrottlingIndex", 0xFFFFFFFFu),
        RegValue.Dword("HKLM", Games, "GPU Priority", 8),
        RegValue.Dword("HKLM", Games, "Priority", 6),
        RegValue.Text("HKLM", Games, "Scheduling Category", "High"),
        RegValue.Text("HKLM", Games, "SFIO Priority", "High")
    ];
}

public sealed class CpuPriorityTweak : RegistryTweak
{
    public override string Id => "cpu-priority";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Balanced;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 38)
    ];
}

public sealed class MouseAccelerationTweak : RegistryTweak
{
    private const string Path = @"Control Panel\Mouse";
    public override string Id => "mouse-accel";
    public override TweakCategory Category => TweakCategory.Gaming;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Maximum;

    protected override IEnumerable<RegValue> Values =>
    [
        RegValue.Text("HKCU", Path, "MouseSpeed", "0"),
        RegValue.Text("HKCU", Path, "MouseThreshold1", "0"),
        RegValue.Text("HKCU", Path, "MouseThreshold2", "0")
    ];

    protected override void Apply(ChangeContext context)
    {
        base.Apply(context);
        NativeMethods.SystemParametersInfo(NativeMethods.SpiSetMouse, 0, [0, 0, 0], NativeMethods.SpifUpdateAndBroadcast);
    }
}

public sealed class NagleTweak : RegistryTweak
{
    private const string Interfaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    public override string Id => "nagle";
    public override TweakCategory Category => TweakCategory.Network;
    public override RiskLevel Risk => RiskLevel.Low;
    public override Preset Preset => Preset.Maximum;

    public override string? UnavailableReason(SystemInfo info) =>
        ActiveInterfaces().Any() ? null : Loc.T("unavail.network");

    protected override IEnumerable<RegValue> Values => ActiveInterfaces().SelectMany(path => new[]
    {
        RegValue.Dword("HKLM", path, "TcpAckFrequency", 1),
        RegValue.Dword("HKLM", path, "TCPNoDelay", 1)
    }).ToList();

    private static IEnumerable<string> ActiveInterfaces()
    {
        foreach (var id in RegistryStore.SubKeys("HKLM", Interfaces))
        {
            var path = $@"{Interfaces}\{id}";
            var dhcp = RegistryStore.ReadValue("HKLM", path, "DhcpIPAddress") as string;
            var fixedAddress = (RegistryStore.ReadValue("HKLM", path, "IPAddress") as string[])?.FirstOrDefault();
            if (IsReal(dhcp) || IsReal(fixedAddress)) yield return path;
        }
    }

    private static bool IsReal(string? address) => !string.IsNullOrWhiteSpace(address) && address != "0.0.0.0";
}
