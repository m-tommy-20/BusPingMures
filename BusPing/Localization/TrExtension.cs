namespace BusPing.Localization;

/// <summary>
/// XAML helper: <c>Text="{loc:Tr Tab_Home}"</c>. It returns a binding to the
/// localization source, so switching language updates the page in place.
/// </summary>
[ContentProperty(nameof(Key))]
public sealed class TrExtension : IMarkupExtension
{
    public string Key { get; set; } = string.Empty;

    public object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]")
        {
            Source = Loc.Current,
            Mode = BindingMode.OneWay,
        };
}
