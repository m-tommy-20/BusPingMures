using BusPing.Localization;
using BusPing.Views;
using Microsoft.Extensions.DependencyInjection;

namespace BusPing;

public partial class AppShell : Shell
{
    // Routing is global in MAUI; register it once per process.
    private static bool _routesRegistered;

    public AppShell(IServiceProvider services)
    {
        InitializeComponent();
        BuildTabs(services);

        if (!_routesRegistered)
        {
            Routing.RegisterRoute(nameof(WatchEditorPage), new DiRouteFactory<WatchEditorPage>(services));
            Routing.RegisterRoute(nameof(EditWatchPage), new DiRouteFactory<EditWatchPage>(services));
            Routing.RegisterRoute(nameof(BatteryHelpPage), new DiRouteFactory<BatteryHelpPage>(services));
            _routesRegistered = true;
        }
    }

    private void BuildTabs(IServiceProvider services)
    {
        var tabs = new TabBar();
        tabs.Items.Add(CreateTab("home", "Tab_Home", "tab_home.png", services.GetRequiredService<DashboardPage>));
        tabs.Items.Add(CreateTab("commute", "Tab_Commute", "tab_map.png", services.GetRequiredService<CommutePage>));
        tabs.Items.Add(CreateTab("routes", "Tab_Routes", "tab_routes.png", services.GetRequiredService<RoutesPage>));
        tabs.Items.Add(CreateTab("watches", "Tab_Watches", "tab_watches.png", services.GetRequiredService<WatchesPage>));
        tabs.Items.Add(CreateTab("settings", "Tab_Settings", "tab_settings.png", services.GetRequiredService<SettingsPage>));

        Items.Add(tabs);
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
    /// instantiated by XAML, so pages can take constructor dependencies. The
    /// title is bound to the localization source, so it changes in place.
    /// </summary>
    private static ShellContent CreateTab(
        string route, string titleKey, string icon, Func<Page> factory)
    {
        var content = new ShellContent
        {
            Route = route,
            Icon = icon,
            ContentTemplate = new DataTemplate(() => factory()),
        };

        content.SetBinding(
            ShellContent.TitleProperty,
            new Binding($"[{titleKey}]") { Source = Loc.Current, Mode = BindingMode.OneWay });

        return content;
    }
}
