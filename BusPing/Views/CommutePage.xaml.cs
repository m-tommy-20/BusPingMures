using BusPing.ViewModels;

namespace BusPing.Views;

public partial class CommutePage : ContentPage
{
    private readonly CommuteViewModel _viewModel;

    public CommutePage(CommuteViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.InitializeAsync();
    }
}
