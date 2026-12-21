using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace Kadri.App.Localization;

/// <summary><c>Text="{l:T ImportButton}"</c>: a string that follows the chosen language.</summary>
public sealed class TExtension : MarkupExtension
{
    public TExtension(string key) => Key = key;

    public string Key { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
}
