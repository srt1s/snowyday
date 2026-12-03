using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace ChristmasSnow;

public enum LightTheme
{
    ClassicFestive = 0,
    WarmGold = 1,
    FrostyIce = 2,
    Off = 3
}

public sealed class AppConfig
{
    public int FlakeCount { get; set; } = 220;
    public float SnowSpeed { get; set; } = 1.0f;
    public float WindStrength { get; set; } = 1.0f;
    public float MaxWindowSnow { get; set; } = 30.0f;
    public float MaxGroundSnow { get; set; } = 28.0f;
    public float AccumulateRate { get; set; } = 1.15f;
    public bool StackOnWindows { get; set; } = true;
    public bool StackOnDesktop { get; set; } = false;
    public bool HideInFullscreen { get; set; } = true;
    public bool MouseBreeze { get; set; } = true;
    public bool FrostVignette { get; set; } = false;
    public bool CrystalFlakes { get; set; } = true;
    public LightTheme LightsTheme { get; set; } = LightTheme.ClassicFestive;
    public float LightsBrightness { get; set; } = 1.0f;
    public bool IsPaused { get; set; } = false;

    // Zero-trace by default: settings stay in memory unless user explicitly enables persistence
    public bool PersistSettings { get; set; } = false;

    public static bool IsTurkish =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("tr", StringComparison.OrdinalIgnoreCase);

    private static readonly string ConfigDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChristmasSnow");
    private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");
    private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRegName = "ChristmasSnowOverlay";

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json);
                if (loaded is not null)
                    return loaded;
            }
        }
        catch
        {
            // Fall back to clean defaults
        }
        return new AppConfig();
    }

    public void Save()
    {
        if (!PersistSettings)
            return;

        try
        {
            Directory.CreateDirectory(ConfigDir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }
        catch
        {
            // Non-fatal
        }
    }

    public static void CleanAllTraces()
    {
        try
        {
            SetAutoStart(false);
            if (Directory.Exists(ConfigDir))
                Directory.Delete(ConfigDir, recursive: true);
        }
        catch
        {
            // Non-fatal
        }
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, false);
            return key?.GetValue(AppRegName) is string val && !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public static void SetAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true);
            if (key is null) return;
            if (enable)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                    key.SetValue(AppRegName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(AppRegName, false);
            }
        }
        catch
        {
            // Non-fatal
        }
    }
}
