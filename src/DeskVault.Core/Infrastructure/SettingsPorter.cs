using System.Text.Json;
using System.Text.Json.Serialization;
using DeskVault.Core.Models;

namespace DeskVault.Core.Infrastructure;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>Export / import of settings and rules as a portable JSON backup.</summary>
public static class SettingsPorter
{
    public const int FormatVersion = 1;

    public sealed class Backup
    {
        public int Version { get; set; } = FormatVersion;
        public DateTime ExportedAt { get; set; } = DateTime.Now;
        public AppSettings Settings { get; set; } = new();
        public List<TidyRule> Rules { get; set; } = new();
    }

    public static string Export(AppSettings settings, IEnumerable<TidyRule> rules)
    {
        var backup = new Backup { Settings = settings.Clone(), Rules = rules.Select(r => r.Clone()).ToList() };
        backup.Settings.NativeIconsHiddenByApp = false;
        return JsonSerializer.Serialize(backup, JsonDefaults.Options);
    }

    public static Backup Import(string json)
    {
        Backup? backup;
        try
        {
            backup = JsonSerializer.Deserialize<Backup>(json, JsonDefaults.Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid backup file.", ex);
        }
        if (backup == null || backup.Version < 1 || backup.Version > FormatVersion)
            throw new InvalidDataException("Unsupported backup version.");
        backup.Settings = (backup.Settings ?? new AppSettings()).Normalize();
        if (backup.Settings.ArchiveRoot.Length == 0) backup.Settings.ArchiveRoot = DataPaths.DefaultArchiveRoot;
        backup.Rules ??= new List<TidyRule>();
        backup.Settings.NativeIconsHiddenByApp = false;
        for (var i = 0; i < backup.Rules.Count; i++)
        {
            backup.Rules[i].Id = 0;
            backup.Rules[i].Priority = i;
        }
        return backup;
    }
}
