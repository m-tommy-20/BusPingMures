using System.Collections.ObjectModel;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusPing.ViewModels;

public sealed partial class AlertsViewModel : BaseViewModel
{
    private readonly IAlertHistoryRepository _repository;
    private readonly ISettingsService _settings;

    private IReadOnlyList<AlertEvent> _events = [];

    public AlertsViewModel(IAlertHistoryRepository repository, ISettingsService settings)
    {
        _repository = repository;
        _settings = settings;
        Title = Loc.T("Alerts_Title");
    }

    public string Title { get; }

    [ObservableProperty]
    private int _totalCount;

    [ObservableProperty]
    private string _averageEtaText = "—";

    [ObservableProperty]
    private bool _isEmpty = true;

    public ObservableCollection<AlertItemViewModel> Alerts { get; } = [];

    /// <summary>Alerts per day, newest first (LINQ GroupBy + Count).</summary>
    public ObservableCollection<string> DailySummary { get; } = [];

    protected override void RefreshLocalizedText()
    {
        base.RefreshLocalizedText();
        RebuildDisplay();
    }

    public async Task InitializeAsync() => await LoadAsync();

    [RelayCommand]
    private async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            _events = await _repository.GetAllAsync();
            RebuildDisplay();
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

    private void RebuildDisplay()
    {
        Alerts.Clear();
        foreach (var alertEvent in _events)
        {
            Alerts.Add(new AlertItemViewModel(alertEvent));
        }

        TotalCount = _events.Count;
        AverageEtaText = _events.Count == 0
            ? "—"
            : _events.Average(e => e.EtaMinutes).ToString("0.0", Loc.Culture) + " min";

        DailySummary.Clear();
        foreach (var group in _events
                     .GroupBy(e => e.FiredAt.ToLocalTime().Date)
                     .OrderByDescending(g => g.Key)
                     .Take(14))
        {
            DailySummary.Add(Loc.F(
                "Alerts_Daily",
                group.Key.ToString("MMM d", Loc.Culture),
                Loc.Count(group.Count(), "Noun_Alert_One", "Noun_Alert_Many")));
        }

        IsEmpty = _events.Count == 0;
    }

    [RelayCommand]
    private static Task CloseAsync() => Shell.Current.Navigation.PopModalAsync();

    [RelayCommand]
    private async Task ClearAsync()
    {
        if (_settings.Current.ConfirmBeforeDelete && Shell.Current is { } shell)
        {
            var confirmed = await shell.DisplayAlertAsync(
                Loc.T("Alerts_ClearConfirmTitle"),
                Loc.T("Alerts_ClearConfirmMessage"),
                Loc.T("Alerts_Clear"),
                Loc.T("Common_Cancel"));

            if (!confirmed)
            {
                return;
            }
        }

        await _repository.ClearAsync();
        await LoadAsync();
    }
}
