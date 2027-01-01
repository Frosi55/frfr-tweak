using System.Globalization;
using Microsoft.Win32;

namespace FrFrTweak.Core;

public sealed record RegValue(string Hive, string Path, string Name, object Value, RegistryValueKind Kind)
{
    public static RegValue Dword(string hive, string path, string name, int value) =>
        new(hive, path, name, value, RegistryValueKind.DWord);

    public static RegValue Dword(string hive, string path, string name, uint value) =>
        new(hive, path, name, unchecked((int)value), RegistryValueKind.DWord);

    public static RegValue Text(string hive, string path, string name, string value) =>
        new(hive, path, name, value, RegistryValueKind.String);

    public static RegValue Binary(string hive, string path, string name, byte[] value) =>
        new(hive, path, name, value, RegistryValueKind.Binary);

    public string Display => Kind switch
    {
        RegistryValueKind.Binary => Convert.ToHexString((byte[])Value),
        RegistryValueKind.DWord => unchecked((uint)(int)Value).ToString(CultureInfo.InvariantCulture),
        _ => Value.ToString() ?? ""
    };
}

public sealed class RegistrySnapshot
{
    public string Hive { get; set; } = "";
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Existed { get; set; }
    public string? Kind { get; set; }
    public string? Data { get; set; }
}

public static class RegistryStore
{
    public static RegistryKey Root(string hive) => hive switch
    {
        "HKLM" => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
        "HKCU" => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
        _ => throw new ArgumentException(hive)
    };

    public static bool KeyExists(string hive, string path)
    {
        using var root = Root(hive);
        using var key = root.OpenSubKey(path);
        return key is not null;
    }

    public static object? ReadValue(string hive, string path, string name)
    {
        using var root = Root(hive);
        using var key = root.OpenSubKey(path);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public static IReadOnlyList<string> SubKeys(string hive, string path)
    {
        using var root = Root(hive);
        using var key = root.OpenSubKey(path);
        return key?.GetSubKeyNames() ?? [];
    }

    public static RegistrySnapshot Read(string hive, string path, string name)
    {
        var snapshot = new RegistrySnapshot { Hive = hive, Path = path, Name = name };
        using var root = Root(hive);
        using var key = root.OpenSubKey(path);
        if (key is null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase)) return snapshot;
        var kind = key.GetValueKind(name);
        var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        snapshot.Existed = true;
        snapshot.Kind = kind.ToString();
        snapshot.Data = Encode(value, kind);
        return snapshot;
    }

    public static void Write(string hive, string path, string name, object value, RegistryValueKind kind)
    {
        using var root = Root(hive);
        using var key = root.CreateSubKey(path, true);
        key.SetValue(name, value, kind);
    }

    public static void Write(RegValue value) => Write(value.Hive, value.Path, value.Name, value.Value, value.Kind);

    public static void Restore(RegistrySnapshot snapshot)
    {
        using var root = Root(snapshot.Hive);
        if (!snapshot.Existed)
        {
            using var existing = root.OpenSubKey(snapshot.Path, true);
            existing?.DeleteValue(snapshot.Name, false);
            return;
        }

        var kind = Enum.Parse<RegistryValueKind>(snapshot.Kind!);
        using var key = root.CreateSubKey(snapshot.Path, true);
        key.SetValue(snapshot.Name, Decode(snapshot.Data, kind), kind);
    }

    public static bool Matches(RegValue expected)
    {
        var actual = ReadValue(expected.Hive, expected.Path, expected.Name);
        return actual switch
        {
            null => false,
            byte[] bytes when expected.Value is byte[] wanted => bytes.SequenceEqual(wanted),
            int number when expected.Value is int wanted => number == wanted,
            string text when expected.Value is string wanted => string.Equals(text, wanted, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static string? Encode(object? value, RegistryValueKind kind) => value switch
    {
        null => null,
        byte[] bytes => Convert.ToHexString(bytes),
        string[] lines => string.Join('\u0001', lines),
        int number => number.ToString(CultureInfo.InvariantCulture),
        long number => number.ToString(CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    private static object Decode(string? data, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => int.Parse(data ?? "0", CultureInfo.InvariantCulture),
        RegistryValueKind.QWord => long.Parse(data ?? "0", CultureInfo.InvariantCulture),
        RegistryValueKind.Binary => Convert.FromHexString(data ?? ""),
        RegistryValueKind.MultiString => (data ?? "").Split('\u0001'),
        _ => data ?? ""
    };
}
