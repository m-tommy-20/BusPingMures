using System.Collections.ObjectModel;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services;
using BusPing.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BusPing.ViewModels;

public sealed partial class WatchesViewModel : BaseViewModel
{
    private readonly IWatchRepository _repository;
    private readonly IWatchScheduler _scheduler;
    private readonly IGtfsService _gtfs;

    private IReadOnlyList<WatchRule> _rules = [];
    private GtfsData? _data;

    public WatchesViewModel(
        IWatchRepository repository,
        IWatchScheduler scheduler,
        IGtfsService gtfs)
    {
        _repository = repository;
        _scheduler = scheduler;
        _gtfs = gtfs;
        Title = Loc.T("Tab_Watches");
    }

    public string Title { get; }

    [ObservableProperty]
    private bool _isEmpty = true;

    public ObservableCollection<WatchCardViewModel> Watches { get; } = [];

    protected override void RefreshLocalizedText()
    {
        base.RefreshLocalizedText();
        RebuildWatches();
    }

    public async Task InitializeAsync() => await LoadAsync();

    [RelayCommand]
    private async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            _rules = await _repository.GetAllAsync();
            _data = await _gtfs.LoadAsync();
            RebuildWatches();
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

    private void RebuildWatches()
    {
        Watches.Clear();
        if (_data is null)
        {
            IsEmpty = true;
            return;
        }

        foreach (var rule in _rules
                     .OrderBy(r => r.RouteShortName, RouteNumberComparer.Instance)
                     .ThenBy(r => r.WindowStartMinutes))
        {
            Watches.Add(new WatchCardViewModel(rule, OriginFor(rule, _data)));
        }

        IsEmpty = Watches.Count == 0;
    }

    private static string? OriginFor(WatchRule rule, GtfsData data)
    {
        if (!string.IsNullOrWhiteSpace(rule.OriginStopName))
        {
            return rule.OriginStopName;
        }

        var trip = data.Trips.Values.FirstOrDefault(t =>
            t.RouteId == rule.RouteId && t.DirectionId == rule.DirectionId);
        var first = trip is null ? null : data.StopTimes(trip.Id).FirstOrDefault();
        return first is null ? null : data.FindStop(first.StopId)?.Name;
    }

    [RelayCommand]
    private async Task ToggleAsync(WatchCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        card.Watch.Enabled = !card.Watch.Enabled;
        await _repository.UpsertAsync(card.Watch);
        await _scheduler.RescheduleAllAsync();
        await LoadAsync();
    }

    [RelayCommand]
    private static Task AddAsync() => Shell.Current.GoToAsync(nameof(Views.WatchEditorPage));

    [RelayCommand]
    private static Task EditAsync(WatchCardViewModel? card) =>
        card is null
            ? Task.CompletedTask
            : Shell.Current.GoToAsync($"{nameof(Views.EditWatchPage)}?watchId={card.Watch.Id}");
}
