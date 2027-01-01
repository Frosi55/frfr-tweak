using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace FrFrTweak.Localization;

public sealed class Loc : INotifyPropertyChanged
{
    private Dictionary<string, string> current = [];
    private readonly Dictionary<string, string> fallback;

    private Loc()
    {
        fallback = Load("en");
        current = fallback;
    }

    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? LanguageChanged;

    public string Language { get; private set; } = "en";

    public bool IsArabic => Language == "ar";

    public FlowDirection FlowDirection => IsArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public string this[string key] =>
        current.TryGetValue(key, out var value) ? value :
        fallback.TryGetValue(key, out var english) ? english : key;

    public static string T(string key) => Instance[key];

    public static string F(string key, params object?[] args) => string.Format(Instance[key], args);

    public void SetLanguage(string language)
    {
        Language = language == "ar" ? "ar" : "en";
        current = Language == "en" ? fallback : Load(Language);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsArabic)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FlowDirection)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    private static Dictionary<string, string> Load(string language)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"FrFrTweak.Localization.{language}.json");
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        return JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd()) ?? [];
    }
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension()
    {
    }

    public TExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
