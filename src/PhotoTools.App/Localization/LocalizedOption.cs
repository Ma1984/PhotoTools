using System.ComponentModel;

namespace PhotoTools.App.Localization;

/// <summary>A choice in a combo box with a localized label that follows language changes.</summary>
public abstract class LocalizedOption : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs LabelChanged = new(nameof(Label));

    protected LocalizedOption(string labelKey)
    {
        LabelKey = labelKey;
        // Options are static and live as long as the app, so the subscription never needs removing.
        Loc.Instance.CultureChanged += (_, _) => PropertyChanged?.Invoke(this, LabelChanged);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string LabelKey { get; }

    public string Label => Loc.Instance[LabelKey];

    protected void RaisePropertyChanged(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public override string ToString()
    {
        return Label;
    }
}

/// <summary>A <see cref="LocalizedOption"/> carrying a value, typically an enum member.</summary>
public sealed class LocalizedOption<T>(T value, string labelKey) : LocalizedOption(labelKey)
{
    public T Value { get; } = value;
}
