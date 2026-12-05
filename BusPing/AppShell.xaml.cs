using BusPing.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BusPing;

public partial class AppShell : Shell
{
    public AppShell(IServiceProvider services)
    {
        InitializeComponent();

        var tabs = new TabBar();
        tabs.Items.Add(CreateTab("Dashboard", "tab_home.png", services.GetRequiredService<DashboardPage>));
        tabs.Items.Add(CreateTab("Commute", "tab_commute.png", services.GetRequiredService<CommutePage>));
        tabs.Items.Add(CreateTab("Routes", "tab_routes.png", services.GetRequiredService<RoutesPage>));
        tabs.Items.Add(CreateTab("Watches", "tab_watches.png", services.GetRequiredService<WatchesPage>));
        tabs.Items.Add(CreateTab("Settings", "tab_settings.png", services.GetRequiredService<SettingsPage>));

        Items.Add(tabs);

        Routing.RegisterRoute(nameof(WatchEditorPage), new DiRouteFactory<WatchEditorPage>(services));
        Routing.RegisterRoute(nameof(EditWatchPage), new DiRouteFactory<EditWatchPage>(services));
        Routing.RegisterRoute(nameof(BatteryHelpPage), new DiRouteFactory<BatteryHelpPage>(services));
    }

    /// <summary>Creates a page from the DI container for a registered Shell route.</summary>
    private sealed class DiRouteFactory<TPage>(IServiceProvider services) : RouteFactory
        where TPage : Element
    {
        public override Element GetOrCreate() => services.GetRequiredService<TPage>();

        public override Element GetOrCreate(IServiceProvider serviceProvider) =>
            serviceProvider.GetRequiredService<TPage>();
    }

    /// <summary>
    /// A tab whose content is resolved from the DI container instead of being
    /// instantiated by XAML, so pages can take constructor dependencies.
    /// </summary>
    private static ShellContent CreateTab(string title, string icon, Func<Page> factory) => new()
    {
        Title = title,
        Route = title,
        Icon = icon,
        ContentTemplate = new DataTemplate(() => factory()),
    };
}
