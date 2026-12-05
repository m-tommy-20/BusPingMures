namespace BusPing.Models;

public enum AppThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>User settings, persisted in MAUI Preferences.</summary>
public sealed class AppSettings
{
    public AppThemeMode Theme { get; set; } = AppThemeMode.System;

    /// <summary>Seconds between live-data polls while a watch window is active.</summary>
    public int PollSeconds { get; set; } = 5;

    public int DefaultLeadMinutes { get; set; } = 5;

    public bool SoundEnabled { get; set; } = true;

    public bool ConfirmBeforeDelete { get; set; } = true;

    /// <summary>"system", "en", "ro" or "hu".</summary>
    public string Language { get; set; } = "system";

    /// <summary>Developer section in Settings; unlocked by tapping About 10×.</summary>
    public bool DeveloperModeUnlocked { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
