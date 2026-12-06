using BusPing.Localization;
using BusPing.Models;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;

namespace BusPing.ViewModels;

public sealed partial class SettingsViewModel : BaseViewModel
{
    private readonly ISettingsService _settings;
    private readonly IGtfsService _gtfs;
    private readonly IWatchScheduleSynchronizer _scheduleSync;
    private readonly IBatteryOptimizationService _battery;
    private readonly IServiceProvider _services;
    private readonly IWatchHost _host;

    public SettingsViewModel(
        ISettingsService settings,
        IGtfsService gtfs,
        IWatchScheduleSynchronizer scheduleSync,
        IBatteryOptimizationService battery,
        IServiceProvider services,
        IWatchHost host)
    {
        _settings = settings;
        _gtfs = gtfs;
        _scheduleSync = scheduleSync;
        _battery = battery;
        _services = services;
        _host = host;
        _isWatching = host.IsRunning;
        _isBatteryExempt = battery.IsExempt;
        _devModeUnlocked = settings.Current.DeveloperModeUnlocked;

        var current = settings.Current;
        _themeIndex = (int)current.Theme;
        _pollSeconds = current.PollSeconds;
        _defaultLeadMinutes = current.DefaultLeadMinutes;
        _soundEnabled = current.SoundEnabled;

        _themeOptions = [Loc.T("Settings_FollowSystem"), Loc.T("Settings_Light"), Loc.T("Settings_Dark")];
        _languageOptions = Loc.Codes.Select(Loc.DisplayName).ToArray();
        var languageIndex = Array.IndexOf(Loc.Codes, current.Language);
        _languageIndex = languageIndex < 0 ? 0 : languageIndex;
    }

    public string Title => Loc.T("Tab_Settings");

    [ObservableProperty]
    private string[] _themeOptions = [];

    [ObservableProperty]
    private string[] _languageOptions = [];

    [ObservableProperty]
    private int _themeIndex;

    [ObservableProperty]
    private int _languageIndex;

    private bool _themeReady;
    private bool _languageReady;

    partial void OnThemeIndexChanged(int value)
    {
        if (value is < 0 or > 2)
        {
            return;
        }

        // Apply immediately so the change is visible before saving.
        _settings.ApplyTheme((AppThemeMode)value);

        // Persist as soon as the user picks a theme; this keeps the choice even
        // if the app is killed before Save is pressed.
        if (_themeReady)
        {
            _ = _settings.SetThemeAsync((AppThemeMode)value);
        }
    }

    /// <summary>
    /// Called when the Settings page appears; the initial picker assignment is
    /// not treated as a user change.
    /// </summary>
    public void MarkReady()
    {
        _themeReady = true;
        _languageReady = true;
    }

    partial void OnLanguageIndexChanged(int value)
    {
        if (!_languageReady || value < 0 || value >= Loc.Codes.Length)
        {
            return;
        }

        _ = ChangeLanguageAsync(Loc.Codes[value]);
    }

    private async Task ChangeLanguageAsync(string code)
    {
        if (string.Equals(_settings.Current.Language, code, StringComparison.Ordinal))
        {
            return;
        }

        var updated = _settings.Current.Clone();
        updated.Language = code;
        await _settings.SaveAsync(updated);
    }

    protected override void RefreshLocalizedText()
    {
        var languageIndex = Math.Max(0, Array.IndexOf(Loc.Codes, _settings.Current.Language));
        var themeIndex = ThemeIndex;

        ThemeOptions = [Loc.T("Settings_FollowSystem"), Loc.T("Settings_Light"), Loc.T("Settings_Dark")];
        LanguageOptions = Loc.Codes.Select(Loc.DisplayName).ToArray();
        LanguageIndex = languageIndex;
        ThemeIndex = themeIndex;

        base.RefreshLocalizedText();
    }

    [ObservableProperty]
    private int _pollSeconds;

    [ObservableProperty]
    private int _defaultLeadMinutes;

    [ObservableProperty]
    private bool _soundEnabled;

    public string PollSecondsText => Loc.F("Settings_PollEvery", PollSeconds);

    public string DefaultLeadText => Loc.F(
        "Settings_DefaultWarning",
        Loc.Count(DefaultLeadMinutes, "Noun_Minute_One", "Noun_Minute_Many"));

    partial void OnPollSecondsChanged(int value) => OnPropertyChanged(nameof(PollSecondsText));

    partial void OnDefaultLeadMinutesChanged(int value) => OnPropertyChanged(nameof(DefaultLeadText));

    [ObservableProperty]
    private string _scheduleStatus = string.Empty;

    [ObservableProperty]
    private bool _isBatteryExempt;

    [ObservableProperty]
    private bool _devModeUnlocked;

    [ObservableProperty]
    private bool _isWatching;

    [ObservableProperty]
    private string _devTapHint = string.Empty;

    [ObservableProperty]
    private bool _showDevHint;

    private int _aboutTapCount;
    private int _hintVersion;

    public bool IsNotWatching => !IsWatching;

    public string WatchingChipText => IsWatching ? Loc.T("Settings_Watching") : Loc.T("Settings_Off");
    public string WatchingTone => IsWatching ? "Success" : "Neutral";

    public string WatchingSummary => IsWatching
        ? Loc.T("Settings_WatchingSummaryOn")
        : Loc.T("Settings_WatchingSummaryOff");

    partial void OnIsWatchingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotWatching));
        OnPropertyChanged(nameof(WatchingChipText));
        OnPropertyChanged(nameof(WatchingTone));
        OnPropertyChanged(nameof(WatchingSummary));
    }

    public void RefreshWatchingStatus() => IsWatching = _host.IsRunning;

    [RelayCommand]
    private async Task StartWatchingAsync()
    {
        await _host.StartAsync();
        for (var attempt = 0; attempt < 25 && !_host.IsRunning; attempt++)
        {
            await Task.Delay(100);
        }

        IsWatching = _host.IsRunning;
        StatusMessage = IsWatching
            ? Loc.T("Settings_WatchingStarted")
            : Loc.T("Settings_WatchingStartFailed");
        HasError = !IsWatching;
    }

    [RelayCommand]
    private async Task StopWatchingAsync()
    {
        await _host.StopAsync();
        for (var attempt = 0; attempt < 25 && _host.IsRunning; attempt++)
        {
            await Task.Delay(100);
        }

        IsWatching = _host.IsRunning;
        StatusMessage = Loc.T("Settings_WatchingStopped");
        HasError = false;
    }

    /// <summary>Hides the developer section again.</summary>
    [RelayCommand]
    private async Task DisableDeveloperModeAsync()
    {
        DevModeUnlocked = false;
        _aboutTapCount = 0;
        ShowDevHint = false;
        await PersistDeveloperModeAsync(false);
    }

    /// <summary>Hidden developer access: ten taps on the About heading.</summary>
    [RelayCommand]
    private async Task AboutTappedAsync()
    {
        if (DevModeUnlocked)
        {
            return;
        }

        _aboutTapCount++;

        if (_aboutTapCount < 10)
        {
            if (_aboutTapCount >= 4)
            {
                ShowCountdownHint(10 - _aboutTapCount);
            }

            return;
        }

        DevModeUnlocked = true;
        ShowDevHint = false;
        _aboutTapCount = 0;
        await PersistDeveloperModeAsync(true);

        if (Shell.Current is { } shell)
        {
            await shell.DisplayAlertAsync(
                Loc.T("Settings_DevModeTitle"),
                Loc.T("Settings_DevModeUnlocked"),
                "OK");
        }
    }

    private void ShowCountdownHint(int remaining)
    {
        DevTapHint = Loc.F(
            "Settings_DevTapsRemaining",
            Loc.Count(remaining, "Noun_TapRemaining_One", "Noun_TapRemaining_Many"));
        ShowDevHint = true;

        var version = ++_hintVersion;
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            if (version == _hintVersion)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    ShowDevHint = false;
                    _aboutTapCount = 0;
                });
            }
        });
    }

    private Task PersistDeveloperModeAsync(bool unlocked)
    {
        var updated = _settings.Current.Clone();
        updated.DeveloperModeUnlocked = unlocked;
        return _settings.SaveAsync(updated);
    }

    [RelayCommand]
    private async Task OpenAlertHistoryAsync()
    {
        var page = _services.GetRequiredService<Views.AlertsPage>();
        await Shell.Current.Navigation.PushModalAsync(page);
    }

    public string BatterySummary => IsBatteryExempt
        ? Loc.T("Settings_BatteryExempt")
        : Loc.T("Settings_BatteryOptimised");

    public string BatteryChipText => IsBatteryExempt
        ? Loc.T("Settings_Exempt")
        : Loc.T("Settings_Optimised");
    public string BatteryTone => IsBatteryExempt ? "Success" : "Warning";

    partial void OnIsBatteryExemptChanged(bool value)
    {
        OnPropertyChanged(nameof(BatterySummary));
        OnPropertyChanged(nameof(BatteryChipText));
        OnPropertyChanged(nameof(BatteryTone));
    }

    public void RefreshBatteryStatus() => IsBatteryExempt = _battery.IsExempt;

    [RelayCommand]
    private static Task OpenBatteryHelpAsync() =>
        Shell.Current.GoToAsync(nameof(Views.BatteryHelpPage));

    [RelayCommand]
    private async Task SaveAsync()
    {
        IsBusy = true;
        try
        {
            var updated = _settings.Current.Clone();
            updated.Theme = (AppThemeMode)ThemeIndex;
            updated.PollSeconds = PollSeconds;
            updated.DefaultLeadMinutes = DefaultLeadMinutes;
            updated.SoundEnabled = SoundEnabled;
            updated.ConfirmBeforeDelete = true;
            updated.DeveloperModeUnlocked = DevModeUnlocked;

            await _settings.SaveAsync(updated);
            StatusMessage = Loc.T("Settings_Saved");
            HasError = false;
        }
        catch (Exception ex)
        {
            HasError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshScheduleAsync()
    {
        IsBusy = true;
        ScheduleStatus = Loc.T("Settings_DownloadingSchedule");
        try
        {
            var data = await _gtfs.LoadAsync(forceRefresh: true);
            var snapped = await _scheduleSync.SnapToCurrentScheduleAsync();
            ScheduleStatus =
                Loc.F(
                    "Settings_ScheduleUpdated",
                    Loc.Count(data.Routes.Count, "Noun_Line_One", "Noun_Line_Many"),
                    Loc.Count(data.Stops.Count, "Noun_Stop_One", "Noun_Stop_Many")) +
                (snapped > 0
                    ? " · " + Loc.F(
                        "Settings_ScheduleReAligned",
                        Loc.Count(snapped, "Noun_WatchScheduleReAligned_One", "Noun_WatchScheduleReAligned_Many"))
                    : string.Empty);
            HasError = false;
        }
        catch (Exception ex)
        {
            ScheduleStatus = Loc.T("Settings_UpdateFailed");
            HasError = true;
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ApplyTheme() => _settings.ApplyTheme();
}
