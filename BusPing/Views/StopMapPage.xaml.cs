using System.Text.Json;
using BusPing.Localization;
using BusPing.Models;
using BusPing.Services.Interfaces;

namespace BusPing.Views;

public partial class StopMapPage : ContentPage
{
    private const string StopUrlPrefix = "busping://stop/";

    private readonly IGtfsService _gtfs;
    private readonly ILocationProvider _location;
    private readonly TaskCompletionSource<Stop?> _result = new();
    private bool _loaded;

    public StopMapPage(IGtfsService gtfs, ILocationProvider location)
    {
        InitializeComponent();
        _gtfs = gtfs;
        _location = location;
    }

    public Task<Stop?> PickAsync() => _result.Task;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_loaded)
        {
            return;
        }

        _loaded = true;

        try
        {
            var data = await _gtfs.LoadAsync();
            var location = await _location.GetCurrentAsync();
            MapView.Source = new HtmlWebViewSource { Html = BuildHtml(data.Stops.Values, location) };
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync(
                Loc.T("Map_Title"),
                Loc.F("Map_LoadFailed", ex.Message),
                "OK");
            await CloseAsync(null);
        }
    }

    private static string BuildHtml(IEnumerable<Stop> stops, LocationPoint? location)
    {
        var payload = stops.Select(s => new
        {
            id = s.Id,
            name = s.Name,
            lat = s.Latitude,
            lon = s.Longitude,
        });

        var json = JsonSerializer.Serialize(payload);
        var centerLat = location?.Latitude ?? 46.5386;
        var centerLon = location?.Longitude ?? 24.5572;
        var locationMarker = location is null
            ? string.Empty
            : $"L.circleMarker([{location.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)},{location.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}],{{radius:8,color:'#C0392B',fillColor:'#C0392B',fillOpacity:0.8,weight:2}}).addTo(map).bindTooltip({JsonSerializer.Serialize(Loc.T("Map_YouAreHere"))});";

        return $$"""
<!DOCTYPE html>
<html>
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no" />
  <link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" />
  <style>
    html, body, #map { height: 100%; margin: 0; padding: 0; background: #f5f7fa; }
    .leaflet-tooltip { font-size: 12px; }
  </style>
</head>
<body>
  <div id="map"></div>
  <script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script>
  <script>
    const stops = {{json}};
    const map = L.map('map', { zoomControl: true }).setView([{{centerLat.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, {{centerLon.ToString(System.Globalization.CultureInfo.InvariantCulture)}}], 13);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '&copy; OpenStreetMap contributors'
    }).addTo(map);

    stops.forEach(s => {
      L.circleMarker([s.lat, s.lon], {
        radius: 6, color: '#14284A', weight: 2, fillColor: '#8CC63F', fillOpacity: 0.9
      }).addTo(map)
        .bindTooltip(s.name)
        .on('click', () => { window.location.href = 'busping://stop/' + encodeURIComponent(s.id); });
    });

    {{locationMarker}}
  </script>
</body>
</html>
""";
    }

    private async void OnMapNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (e.Url?.StartsWith(StopUrlPrefix, StringComparison.OrdinalIgnoreCase) != true)
        {
            return;
        }

        e.Cancel = true;

        var id = Uri.UnescapeDataString(e.Url[StopUrlPrefix.Length..]);
        var data = _gtfs.Current;
        var stop = data?.FindStop(id);
        await CloseAsync(stop);
    }

    private async void OnCloseClicked(object? sender, EventArgs e) => await CloseAsync(null);

    private async Task CloseAsync(Stop? stop)
    {
        if (_result.Task.IsCompleted)
        {
            return;
        }

        _result.TrySetResult(stop);
        await Navigation.PopModalAsync();
    }
}
