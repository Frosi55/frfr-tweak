using FrFrTweak.Localization;

namespace FrFrTweak.Core;

public enum RiskLevel
{
    Safe,
    Low,
    Medium
}

public enum Preset
{
    Light = 1,
    Balanced = 2,
    Maximum = 3,
    Manual = 9
}

public enum TweakCategory
{
    Gaming,
    Windows,
    Services,
    Power,
    Network,
    Optional
}

public enum StepStatus
{
    Done,
    Partial,
    Skipped,
    Failed
}

public sealed record StepResult(StepStatus Status, string Message, long BytesFreed = 0)
{
    public static StepResult Done(string message, long freed = 0) => new(StepStatus.Done, message, freed);
    public static StepResult Partial(string message, long freed = 0) => new(StepStatus.Partial, message, freed);
    public static StepResult Skipped(string message) => new(StepStatus.Skipped, message);
    public static StepResult Failed(string message) => new(StepStatus.Failed, message);
}

public interface IStep
{
    string Title { get; }
    string WhatItDoes { get; }
    string Notice { get; }
    RiskLevel Risk { get; }
    string? Extra { get; }
    bool RequiresRestart { get; }
    Task<StepResult> RunAsync(StepContext context, CancellationToken token);
}

public sealed class StepContext
{
    public required BackupSession Session { get; init; }
    public required Func<string, string, bool> Ask { get; init; }
}

public static class RiskInfo
{
    public static string Label(RiskLevel risk) => risk switch
    {
        RiskLevel.Safe => Loc.T("risk.safe"),
        RiskLevel.Low => Loc.T("risk.low"),
        _ => Loc.T("risk.medium")
    };

    public static string Kind(RiskLevel risk) => risk switch
    {
        RiskLevel.Safe => "ok",
        RiskLevel.Low => "info",
        _ => "warn"
    };
}

public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Size(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : value.ToString(value >= 100 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture) + " " + Units[unit];
    }

    public static string Date(DateTime value) =>
        value.ToString("yyyy-MM-dd  HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
