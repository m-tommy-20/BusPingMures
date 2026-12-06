using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Resources;

namespace BusPing.Localization;

/// <summary>
/// Runtime localization. The resx files live under Resources/Localization and
/// the generated satellite assemblies are packaged automatically.
/// </summary>
public static class Loc
{
    public const string System = "system";

    public static readonly string[] Codes = [System, "en", "ro", "hu"];

    private static readonly ResourceManager Resources =
        new("BusPing.Resources.Localization.AppResources", typeof(Loc).Assembly);

    private static CultureInfo _systemCulture = CultureInfo.CurrentUICulture;
    private static CultureInfo _culture = CultureInfo.CurrentUICulture;
    private static string _language = System;

    /// <summary>Binding source for XAML: updates every label in place.</summary>
    public static readonly BindingSource Current = new();

    private static readonly List<Subscription> Subscriptions = [];

    public static string Language => _language;

    /// <summary>
    /// The culture to use for dates, numbers and resource lookups. Never rely
    /// on the ambient thread culture: this is set exactly once per language.
    /// </summary>
    public static CultureInfo Culture => _culture;

    public static event EventHandler? LanguageChanged
    {
        add
        {
            if (value is not null)
            {
                Subscriptions.Add(new Subscription(value));
            }
        }
        remove
        {
            Subscriptions.RemoveAll(subscription => subscription.Matches(value));
        }
    }

    /// <summary>Applies the saved language before any page is created.</summary>
    public static void Initialize(string? language)
    {
        _systemCulture = CultureInfo.CurrentUICulture;
        Apply(language, raiseEvent: false);
    }

    public static void SetLanguage(string? language) => Apply(language, raiseEvent: true);

    public static string T(string key) =>
        Resources.GetString(key, _culture) ?? key;

    public static string F(string key, params object[] args) =>
        string.Format(_culture, T(key), args);

    /// <summary>
    /// Formats "1 trip" / "2 trips" / Romanian "20 de curse". The noun phrase
    /// carries its own gender/number, so callers only pass the two resource
    /// keys that describe the singular and plural noun.
    /// </summary>
    public static string Count(int count, string singularKey, string pluralKey)
    {
        var noun = T(count == 1 ? singularKey : pluralKey);

        // Romanian inserts "de" for 20 and above, except 101-119, 201-219, ...
        if (_language == "ro" &&
            count >= 20 &&
            (count % 100 == 0 || count % 100 >= 20))
        {
            return $"{count} de {noun}";
        }

        return $"{count} {noun}";
    }

    public static string DisplayName(string code) => code switch
    {
        "en" => "English",
        "ro" => "Română",
        "hu" => "Magyar",
        _ => T("Settings_LanguageSystem"),
    };

    private static void Apply(string? language, bool raiseEvent)
    {
        var code = Resolve(language);
        var culture = code switch
        {
            "ro" => CultureInfo.GetCultureInfo("ro-RO"),
            "hu" => CultureInfo.GetCultureInfo("hu-HU"),
            _ => CultureInfo.GetCultureInfo("en-US"),
        };

        _culture = culture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        var changed = !string.Equals(_language, code, StringComparison.Ordinal);
        _language = code;

        if (!changed)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            // CurrentCulture is thread-local; make sure the UI thread formats
            // dates and numbers in the newly selected language too.
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            Current.RaiseAll();
            if (raiseEvent)
            {
                RaiseLanguageChanged();
            }
        });
    }

    private static void RaiseLanguageChanged()
    {
        for (var i = Subscriptions.Count - 1; i >= 0; i--)
        {
            if (!Subscriptions[i].TryInvoke())
            {
                Subscriptions.RemoveAt(i);
            }
        }
    }

    private static string Resolve(string? language)
    {
        if (language is "en" or "ro" or "hu")
        {
            return language;
        }

        var system = _systemCulture.TwoLetterISOLanguageName;
        return system is "ro" or "hu" ? system : "en";
    }

    /// <summary>
    /// Stores the target weakly so short-lived view models can be collected,
    /// but keeps the method strongly so the delegate itself is not collected
    /// before its target (a plain WeakReference&lt;EventHandler&gt; does that).
    /// </summary>
    private sealed class Subscription
    {
        private readonly WeakReference _target;
        private readonly MethodInfo _method;

        public Subscription(EventHandler handler)
        {
            _target = new WeakReference(handler.Target);
            _method = handler.Method;
        }

        public bool Matches(EventHandler? handler) =>
            handler is not null &&
            ReferenceEquals(_target.Target, handler.Target) &&
            _method == handler.Method;

        public bool TryInvoke()
        {
            var target = _target.Target;
            if (target is null)
            {
                return false;
            }

            _method.Invoke(target, [null, EventArgs.Empty]);
            return true;
        }
    }

    public sealed class BindingSource : INotifyPropertyChanged
    {
        public string this[string key] => T(key);

        public event PropertyChangedEventHandler? PropertyChanged;

        internal void RaiseAll() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
