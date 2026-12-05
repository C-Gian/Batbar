using System.Globalization;

namespace Batbar.App;

/// <summary>
/// UI text in English (default) and Italian. Every visible string goes through here.
/// To add a language: add a dictionary below and an entry in <see cref="Languages"/>.
/// </summary>
internal static class Loc
{
    /// <summary>Language codes offered in settings ("system" = follow Windows).</summary>
    public static readonly (string Code, string Name)[] Languages =
    {
        ("system", "System / Sistema"),
        ("en", "English"),
        ("it", "Italiano"),
    };

    private static readonly Dictionary<string, string> English = new()
    {
        ["RefreshNow"] = "Refresh now",
        ["Exit"] = "Exit",
        ["Settings"] = "Settings…",
        ["StartWithWindows"] = "Start with Windows",
        ["Rename"] = "Rename…",
        ["ResetName"] = "Restore original name",
        ["Icon"] = "Icon",
        ["Hide"] = "Hide this device",
        ["HiddenDevices"] = "Hidden devices",
        ["Show"] = "Show",
        ["Diagnostics"] = "Diagnostics",
        ["CopyReport"] = "Copy device report",
        ["OpenLogFolder"] = "Open log folder",
        ["NoDevices"] = "No devices with a readable battery",
        ["BatteryUnknown"] = "battery not readable",
        ["Charging"] = "charging",
        ["Full"] = "fully charged",
        ["Off"] = "off",
        ["Windows11NotYet"] = "batbar does not support the Windows 11 taskbar yet (coming in a later phase).",
        ["KindMouse"] = "Mouse",
        ["KindKeyboard"] = "Keyboard",
        ["KindHeadset"] = "Headset",
        ["KindController"] = "Controller",
        ["KindUnknown"] = "Generic",
        ["KindAuto"] = "Automatic",
        ["RenameTitle"] = "Rename device",
        ["RenamePrompt"] = "Name shown for this device:",
        ["Ok"] = "OK",
        ["Cancel"] = "Cancel",
        ["SettingsTitle"] = "batbar settings",
        ["SectionGeneral"] = "General",
        ["SectionDevices"] = "Devices",
        ["SectionAlerts"] = "Low battery alert",
        ["RefreshInterval"] = "Full refresh every",
        ["Seconds"] = "seconds",
        ["Minute"] = "minute",
        ["Minutes"] = "minutes",
        ["ShowOff"] = "Show devices that are turned off (dimmed)",
        ["Language"] = "Language",
        ["LanguageRestart"] = "The new language is used from the next menu you open.",
        ["AlertEnabled"] = "Notify me when a battery is low",
        ["AlertThreshold"] = "Threshold",
        ["LowBatteryTitle"] = "Low battery",
        ["LowBatteryText"] = "{0} is at {1}%. Time to charge it.",
        ["ReportCopied"] = "Device report copied to the clipboard.",
    };

    private static readonly Dictionary<string, string> Italian = new()
    {
        ["RefreshNow"] = "Aggiorna ora",
        ["Exit"] = "Esci",
        ["Settings"] = "Impostazioni…",
        ["StartWithWindows"] = "Avvia con Windows",
        ["Rename"] = "Rinomina…",
        ["ResetName"] = "Ripristina nome originale",
        ["Icon"] = "Icona",
        ["Hide"] = "Nascondi questo dispositivo",
        ["HiddenDevices"] = "Dispositivi nascosti",
        ["Show"] = "Mostra",
        ["Diagnostics"] = "Diagnostica",
        ["CopyReport"] = "Copia report dispositivi",
        ["OpenLogFolder"] = "Apri cartella log",
        ["NoDevices"] = "Nessun dispositivo con batteria leggibile",
        ["BatteryUnknown"] = "batteria non leggibile",
        ["Charging"] = "in carica",
        ["Full"] = "carica completa",
        ["Off"] = "spento",
        ["Windows11NotYet"] = "batbar non supporta ancora la taskbar di Windows 11 (arriverà in una fase successiva).",
        ["KindMouse"] = "Mouse",
        ["KindKeyboard"] = "Tastiera",
        ["KindHeadset"] = "Cuffie",
        ["KindController"] = "Controller",
        ["KindUnknown"] = "Generico",
        ["KindAuto"] = "Automatica",
        ["RenameTitle"] = "Rinomina dispositivo",
        ["RenamePrompt"] = "Nome mostrato per questo dispositivo:",
        ["Ok"] = "OK",
        ["Cancel"] = "Annulla",
        ["SettingsTitle"] = "Impostazioni di batbar",
        ["SectionGeneral"] = "Generale",
        ["SectionDevices"] = "Dispositivi",
        ["SectionAlerts"] = "Avviso batteria bassa",
        ["RefreshInterval"] = "Aggiornamento completo ogni",
        ["Seconds"] = "secondi",
        ["Minute"] = "minuto",
        ["Minutes"] = "minuti",
        ["ShowOff"] = "Mostra i dispositivi spenti (attenuati)",
        ["Language"] = "Lingua",
        ["LanguageRestart"] = "La nuova lingua si applica dal prossimo menu che apri.",
        ["AlertEnabled"] = "Avvisami quando una batteria è scarica",
        ["AlertThreshold"] = "Soglia",
        ["LowBatteryTitle"] = "Batteria scarica",
        ["LowBatteryText"] = "{0} è al {1}%. È ora di caricarlo.",
        ["ReportCopied"] = "Report dei dispositivi copiato negli appunti.",
    };

    /// <summary>"system", "en" or "it".</summary>
    public static string Language { get; set; } = "system";

    private static Dictionary<string, string> Current
    {
        get
        {
            var code = Language == "system" ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : Language;
            return code == "it" ? Italian : English;
        }
    }

    public static string T(string key) =>
        Current.TryGetValue(key, out var value) ? value : English.TryGetValue(key, out var en) ? en : key;

    public static string T(string key, params object[] args) => string.Format(T(key), args);
}
