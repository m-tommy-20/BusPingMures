using BusPing.ViewModels;

namespace BusPing.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _viewModel;

    public SettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // The user may have changed the system battery setting elsewhere.
        _viewModel.RefreshBatteryStatus();
        _viewModel.RefreshWatchingStatus();
        _viewModel.MarkReady();
    }
}
