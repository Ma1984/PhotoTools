using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace PhotoTools.App.Localization;

/// <summary>
/// XAML markup extension for a localized text that follows language changes: <c>Text="{l:Tr ButtonScan}"</c>.
/// The key must exist in Strings.resx (a test checks every key used in .axaml files).
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return new ReflectionBinding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
    }
}
