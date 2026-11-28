using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.App.ViewModels.Dashboard;

public sealed partial class RuleRow : ObservableObject
{
    private readonly Action<RuleRow> _toggled;

    public RuleRow(TidyRule rule, Action<RuleRow> toggled)
    {
        Rule = rule;
        _toggled = toggled;
        _enabled = rule.Enabled;
    }

    public TidyRule Rule { get; }
    public string Name => Rule.Name;
    public string Summary => RuleText.Summary(Rule);

    [ObservableProperty] private bool _enabled;

    partial void OnEnabledChanged(bool value)
    {
        Rule.Enabled = value;
        _toggled(this);
    }
}

/// <summary>Human readable rule descriptions in the active language.</summary>
public static class RuleText
{
    public static string Field(ConditionField f) => Loc.T("S.Rule.Field." + f);

    public static string Action(RuleActionType a) => Loc.T("S.Rule.Action." + a);

    public static string Summary(TidyRule r)
    {
        var joiner = r.Match == MatchMode.All ? Loc.T("S.Rule.And") : Loc.T("S.Rule.Or");
        var conds = string.Join(joiner, r.Conditions.Select(c => $"{Field(c.Field)} {Shorten(c.Value)}"));
        var target = r.Action.Type switch
        {
            RuleActionType.MoveTo => " " + Shorten(r.Action.Target.Replace("{ArchiveRoot}", "…"), 48),
            RuleActionType.Rename => " " + (r.Action.RenameTo ?? ""),
            RuleActionType.AddToBox => " " + BoxName(r.Action.Target),
            _ => "",
        };
        var cooldown = r.CooldownDays > 0 ? Loc.F("S.Rule.CooldownShort", r.CooldownDays) : "";
        return $"{conds} → {Action(r.Action.Type)}{target}{cooldown}";
    }

    private static string BoxName(string id) =>
        long.TryParse(id, out var boxId) ? AppHost.Current.Repository.GetBox(boxId)?.Name ?? id : id;

    private static string Shorten(string s, int max = 36) => s.Length <= max ? s : s[..(max - 1)] + "…";
}

/// <summary>Dashboard page 2: auto archive (modes, rules, watch folders, manual clean-up).</summary>
public sealed partial class TidyPageViewModel : ObservableObject, IDisposable
{
    private readonly EventSubscriptions _events = new();
    private bool _loading;

    public TidyPageViewModel()
    {
        Load();
        _events.Add(h => Loc.LanguageChanged += h, h => Loc.LanguageChanged -= h, (_, _) => LoadRules());
    }

    /// <summary>The dashboard closed: no more reloads for this page.</summary>
    public void Dispose() => _events.Dispose();

    public ObservableCollection<string> WatchFolders { get; } = new();
    public ObservableCollection<RuleRow> Rules { get; } = new();

    [ObservableProperty] private bool _tidyEnabled;
    [ObservableProperty] private TidyMode _mode;
    [ObservableProperty] private string _archiveRoot = "";
    [ObservableProperty] private bool _ignoreCooldown;
    [ObservableProperty] private string _pauseText = "";
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private double _scanInterval;

    private void Load()
    {
        _loading = true;
        var s = AppHost.Current.Settings;
        TidyEnabled = s.TidyEnabled;
        Mode = s.TidyMode;
        ArchiveRoot = s.ArchiveRoot;
        ScanInterval = s.ScanIntervalMinutes;
        WatchFolders.Clear();
        foreach (var f in s.WatchFolders) WatchFolders.Add(f);
        UpdatePause();
        _loading = false;
        LoadRules();
    }

    private void LoadRules()
    {
        Rules.Clear();
        foreach (var r in AppHost.Current.Repository.GetRules()) Rules.Add(new RuleRow(r, row => AppHost.Current.Repository.UpdateRule(row.Rule)));
    }

    private void UpdatePause()
    {
        var s = AppHost.Current.Settings;
        IsPaused = s.IsTidyPaused(DateTime.Now);
        PauseText = IsPaused ? Loc.F("S.Tidy.PausedUntil", s.TidyPausedUntil!.Value.ToString("t")) : Loc.T("S.Tidy.Running");
    }

    private void Save() => AppHost.Current.SaveSettings();

    partial void OnTidyEnabledChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.TidyEnabled = value;
        Save();
    }

    partial void OnModeChanged(TidyMode value)
    {
        if (_loading) return;
        AppHost.Current.Settings.TidyMode = value;
        Save();
    }

    partial void OnScanIntervalChanged(double value)
    {
        if (_loading) return;
        AppHost.Current.Settings.ScanIntervalMinutes = Math.Clamp((int)Math.Round(value), 1, 240);
        Save();
    }

    [RelayCommand]
    private void BrowseArchiveRoot()
    {
        var folder = InputDialog.PickFolder(ArchiveRoot);
        if (folder == null) return;
        if (!AppHost.Current.TryEnsureArchiveRoot(folder, notify: true, confirmShared: true)) return;
        ArchiveRoot = folder;
        AppHost.Current.Settings.ArchiveRoot = folder;
        Save();
    }

    [RelayCommand]
    private void OpenArchiveRoot()
    {
        if (!AppHost.Current.TryEnsureArchiveRoot(ArchiveRoot, notify: true)) return;
        ShellActions.OpenFolder(ArchiveRoot);
    }

    [RelayCommand]
    private void AddWatchFolder()
    {
        var folder = InputDialog.PickFolder();
        if (folder == null) return;
        if (DataPaths.IsPublicDesktop(folder))
        {
            ToastService.ShowInfo(Loc.T("S.Tidy.PublicDesktopBlocked"), folder);
            return;
        }
        var s = AppHost.Current.Settings;
        if (s.WatchFolders.Any(f => DataPaths.PathEquals(f, folder))) return;
        s.WatchFolders.Add(folder);
        WatchFolders.Add(folder);
        Save();
    }

    [RelayCommand]
    private void AddDownloads()
    {
        var folder = DataPaths.Downloads;
        var s = AppHost.Current.Settings;
        if (!Directory.Exists(folder) || s.WatchFolders.Any(f => DataPaths.PathEquals(f, folder))) return;
        s.WatchFolders.Add(folder);
        WatchFolders.Add(folder);
        Save();
    }

    [RelayCommand]
    private void RemoveWatchFolder(string? folder)
    {
        if (folder == null) return;
        var s = AppHost.Current.Settings;
        s.WatchFolders.RemoveAll(f => DataPaths.PathEquals(f, folder));
        WatchFolders.Remove(folder);
        Save();
    }

    [RelayCommand]
    private void PreviewCleanup()
    {
        var plan = AppHost.Current.Coordinator.Preview(applyCooldown: !IgnoreCooldown);
        DryRunPreviewDialog.ShowPlan(plan);
    }

    [RelayCommand]
    private void AddRule()
    {
        var rule = new TidyRule
        {
            Name = CoreText.Get("Rule.New"),
            Priority = Rules.Count,
            Conditions = { new RuleCondition(ConditionField.ExtensionIn, "") },
            Action = new RuleAction { Type = RuleActionType.MoveTo, Target = Path.Combine("{ArchiveRoot}", "{EXT}", "{YYYY}-{MM}") },
        };
        if (RuleEditorDialog.Edit(rule, isNew: true)) LoadRules();
    }

    [RelayCommand]
    private void EditRule(RuleRow? row)
    {
        if (row != null && RuleEditorDialog.Edit(row.Rule.Clone(), isNew: false)) LoadRules();
    }

    [RelayCommand]
    private void DeleteRule(RuleRow? row)
    {
        if (row == null) return;
        if (!InputDialog.Confirm(Loc.F("S.Rule.DeleteConfirm", row.Name), null, Loc.T("S.Common.Delete"), danger: true)) return;
        AppHost.Current.Repository.DeleteRule(row.Rule.Id);
        Renumber(Rules.Where(r => r != row).Select(r => r.Rule).ToList());
    }

    [RelayCommand] private void MoveRuleUp(RuleRow? row) => MoveRule(row, -1);
    [RelayCommand] private void MoveRuleDown(RuleRow? row) => MoveRule(row, 1);

    private void MoveRule(RuleRow? row, int delta)
    {
        if (row == null) return;
        var list = Rules.Select(r => r.Rule).ToList();
        var i = list.IndexOf(row.Rule);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return;
        (list[i], list[j]) = (list[j], list[i]);
        Renumber(list);
    }

    /// <summary>Drag &amp; drop reordering from the page.</summary>
    public void MoveRuleTo(RuleRow row, int newIndex)
    {
        var list = Rules.Select(r => r.Rule).ToList();
        list.Remove(row.Rule);
        list.Insert(Math.Clamp(newIndex, 0, list.Count), row.Rule);
        Renumber(list);
    }

    private void Renumber(List<TidyRule> ordered)
    {
        var repo = AppHost.Current.Repository;
        // Every rule's new priority in one transaction.
        repo.RunInTransaction(() =>
        {
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].Priority = i;
                repo.UpdateRule(ordered[i]);
            }
        });
        LoadRules();
    }

    [RelayCommand]
    private void ResetPresets()
    {
        if (!InputDialog.Confirm(Loc.T("S.Rule.ResetConfirm"), Loc.T("S.Rule.ResetDetail"), Loc.T("S.Rule.Reset"), danger: true)) return;
        AppHost.Current.Repository.ReplaceRules(DefaultRulePresets.Create());
        LoadRules();
    }

    [RelayCommand]
    private void PauseHour() => SetPause(DateTime.Now.AddHours(1));

    [RelayCommand]
    private void PauseToday() => SetPause(DateTime.Today.AddDays(1));

    [RelayCommand]
    private void Resume() => SetPause(null);

    private void SetPause(DateTime? until)
    {
        AppHost.Current.Settings.TidyPausedUntil = until;
        Save();
        UpdatePause();
    }
}
