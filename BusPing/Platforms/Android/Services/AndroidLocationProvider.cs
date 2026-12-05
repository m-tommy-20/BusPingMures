using BusPing.Services.Interfaces;
using Microsoft.Maui.ApplicationModel;

namespace BusPing.Services.Android;

public sealed class AndroidLocationProvider : ILocationProvider
{
    public async Task<LocationPoint?> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted)
            {
                status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            }

            if (status != PermissionStatus.Granted)
            {
                return null;
            }

            var location = await Geolocation.Default.GetLocationAsync(
                new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(8)),
                cancellationToken);

            return location is null
                ? null
                : new LocationPoint(location.Latitude, location.Longitude);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
