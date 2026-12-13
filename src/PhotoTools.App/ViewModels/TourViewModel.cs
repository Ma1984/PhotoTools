using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoTools.App.Localization;
using PhotoTools.Core.Settings;

namespace PhotoTools.App.ViewModels;

/// <summary>
/// One stop of the guided tour. <paramref name="Key"/> names the texts (Tour{Key}Title, Tour{Key}Text);
/// <paramref name="Target"/> is the x:Name of the control that gets the outline (null: card in the middle);
/// <paramref name="ToolId"/> switches to that tool first.
/// </summary>
public sealed record TourStep(string Key, string? Target, string? ToolId = null);

/// <summary>
/// The guided tour: a small card that walks through the window and every tool, outlining the part it talks about.
/// Shown once at the first start, again any time with F1 or the "?" button. To change the tour, edit <see cref="Steps"/>
/// and the Tour* strings; a test checks that every target exists in the window and every text in both languages.
/// </summary>
public sealed partial class TourViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Func<string, bool> _selectTool;
    private readonly Func<string?> _currentToolId;
    private string? _toolBefore;

    /// <param name="settings">Remembers that the tour was shown.</param>
    /// <param name="saveSettings">Saves the settings.</param>
    /// <param name="selectTool">Switches to a tool by id (false when the switch is not possible now).</param>
    /// <param name="currentToolId">The active tool, restored when the tour ends.</param>
    public TourViewModel(AppSettings settings, Action saveSettings, Func<string, bool> selectTool, Func<string?> currentToolId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(saveSettings);
        ArgumentNullException.ThrowIfNull(selectTool);
        ArgumentNullException.ThrowIfNull(currentToolId);
        _settings = settings;
        _saveSettings = saveSettings;
        _selectTool = selectTool;
        _currentToolId = currentToolId;
        Loc.Instance.CultureChanged += (_, _) => RaiseTexts();
    }

    public static IReadOnlyList<TourStep> Steps { get; } =
    [
        new("Welcome", null),
        new("Tools", "ToolSwitch"),
        new("Folders", "FolderTree"),
        new("Filmstrip", "FilmstripPane"),
        new("Filter", "SmartFilterButton"),
        new("Info", "InfoPanel"),
        new("Import", "ToolHost", "import"),
        new("Gps", "ToolHost", "gps"),
        new("TimeZone", "ToolHost", "timezone"),
        new("TimeShift", "ToolHost", "timeshift"),
        new("Keywords", "ToolHost", "keywords"),
        new("Rating", "ToolHost", "rating"),
        new("Address", "ToolHost", "address"),
        new("Checks", "ToolHost", "checks"),
        new("Duplicates", "ToolHost", "duplicates"),
        new("Backups", "ToolHost", "backups"),
        new("Save", null),
        new("Settings", "TopButtons"),
    ];

    /// <summary>Raised when the step changed or the tour started/ended; the view moves the outline and the card.</summary>
    public event EventHandler? StepChanged;

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial int Index { get; set; }

    public TourStep Current => Steps[Index];

    public string Title => Loc.Instance[$"Tour{Current.Key}Title"];

    public string Text => Loc.Instance[$"Tour{Current.Key}Text"];

    public string Progress => $"{Index + 1} / {Steps.Count}";

    public bool IsLast => Index == Steps.Count - 1;

    /// <summary>True at the first start, until the tour was finished or closed once.</summary>
    public bool ShouldStartAutomatically => !_settings.TourShown;

    [RelayCommand]
    public void Start()
    {
        _toolBefore = _currentToolId();
        IsActive = true;
        Go(0);
    }

    [RelayCommand]
    private void Next()
    {
        if (IsLast)
        {
            Close();
            return;
        }

        Go(Index + 1);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        Go(Index - 1);
    }

    private bool CanGoBack() => Index > 0;

    [RelayCommand]
    public void Close()
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        if (_toolBefore is not null)
        {
            _selectTool(_toolBefore);
        }

        if (!_settings.TourShown)
        {
            _settings.TourShown = true;
            _saveSettings();
        }

        StepChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Go(int index)
    {
        Index = Math.Clamp(index, 0, Steps.Count - 1);
        if (Current.ToolId is { } tool)
        {
            _selectTool(tool);
        }

        RaiseTexts();
        StepChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseTexts()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(IsLast));
    }
}
