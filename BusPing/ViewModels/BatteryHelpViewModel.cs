using BusPing.Localization;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusPing.ViewModels;

public sealed partial class BatteryHelpViewModel : BaseViewModel
{
    private readonly IBatteryOptimizationService _battery;

    public BatteryHelpViewModel(IBatteryOptimizationService battery)
    {
        _battery = battery;
        Title = Loc.T("Battery_Title");
        _isExempt = battery.IsExempt;
    }

    public string Title { get; }

    [ObservableProperty]
    private bool _isExempt;

    public string StatusTitle => IsExempt
        ? Loc.T("Battery_StatusOk")
        : Loc.T("Battery_StatusWarn");

    public string StatusDetail => IsExempt
        ? Loc.T("Battery_DetailOk")
        : Loc.T("Battery_DetailWarn");

    partial void OnIsExemptChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDetail));
    }

    protected override void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDetail));
    }

    public void RefreshStatus() => IsExempt = _battery.IsExempt;

    [RelayCommand]
    private void RequestExemption() => _battery.RequestExemption();

    [RelayCommand]
    private void OpenSettings() => _battery.OpenAppSettings();

    [RelayCommand]
    private void CheckAgain() => RefreshStatus();
}
