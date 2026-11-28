using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.ViewModels.Dashboard;
using DeskVault.Core.Models;

namespace DeskVault.App.ViewModels;

public sealed record Option<T>(T Value, string Name);

public sealed partial class ConditionRowViewModel : ObservableObject
{
    [ObservableProperty] private ConditionField _field;
    [ObservableProperty] private string _value = "";
}

/// <summary>Block-style rule editor: conditions (AND / OR), action, cooldown and stop-processing.</summary>
public sealed partial class RuleEditorViewModel : ObservableObject
{
    private readonly TidyRule _rule;

    public RuleEditorViewModel(TidyRule rule)
    {
        _rule = rule;
        _name = rule.Name;
        _enabled = rule.Enabled;
        _matchAll = rule.Match == MatchMode.All;
        _targetKind = rule.TargetKind;
        _actionType = rule.Action.Type;
        _actionTarget = rule.Action.Type == RuleActionType.AddToBox ? "" : rule.Action.Target;
        _renameTo = rule.Action.RenameTo ?? "";
        _cooldownDays = rule.CooldownDays;
        _stopProcessing = rule.StopProcessing;
        _scopeFolder = rule.ScopeFolder ?? "";
        _overrideWhitelist = rule.OverrideExtensionWhitelist;
        foreach (var c in rule.Conditions) Conditions.Add(new ConditionRowViewModel { Field = c.Field, Value = c.Value });
        if (Conditions.Count == 0) Conditions.Add(new ConditionRowViewModel());
        Boxes = AppHost.Current.Repository.GetBoxes().Select(b => new Option<long>(b.Id, b.Name)).ToList();
        if (rule.Action.Type == RuleActionType.AddToBox && long.TryParse(rule.Action.Target, out var id)) _boxId = id;
        else _boxId = Boxes.FirstOrDefault()?.Value ?? 0;
        HookDraftChanges();
    }

    public TidyRule Rule => _rule;

    public ObservableCollection<ConditionRowViewModel> Conditions { get; } = new();

    public IReadOnlyList<Option<ConditionField>> Fields { get; } =
        Enum.GetValues<ConditionField>().Select(f => new Option<ConditionField>(f, RuleText.Field(f))).ToList();

    public IReadOnlyList<Option<RuleActionType>> Actions { get; } =
        Enum.GetValues<RuleActionType>().Select(a => new Option<RuleActionType>(a, RuleText.Action(a))).ToList();

    public IReadOnlyList<Option<RuleTargetKind>> TargetKinds { get; } = new[]
    {
        new Option<RuleTargetKind>(RuleTargetKind.Files, Loc.T("S.Rule.Target.Files")),
        new Option<RuleTargetKind>(RuleTargetKind.Folders, Loc.T("S.Rule.Target.Folders")),
        new Option<RuleTargetKind>(RuleTargetKind.Both, Loc.T("S.Rule.Target.Both")),
    };

    public IReadOnlyList<Option<long>> Boxes { get; }

    [ObservableProperty] private string _name;
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private bool _matchAll;
    [ObservableProperty] private RuleTargetKind _targetKind;
    [ObservableProperty] private RuleActionType _actionType;
    [ObservableProperty] private string _actionTarget;
    [ObservableProperty] private string _renameTo;
    [ObservableProperty] private long _boxId;
    [ObservableProperty] private double _cooldownDays;
    [ObservableProperty] private bool _stopProcessing;
    [ObservableProperty] private string _scopeFolder;
    [ObservableProperty] private bool _overrideWhitelist;
    [ObservableProperty] private string? _error;

    public bool ShowTarget => ActionType == RuleActionType.MoveTo;
    public bool ShowRename => ActionType is RuleActionType.MoveTo or RuleActionType.Rename;
    public bool ShowBox => ActionType == RuleActionType.AddToBox;

    partial void OnActionTypeChanged(RuleActionType value)
    {
        OnPropertyChanged(nameof(ShowTarget));
        OnPropertyChanged(nameof(ShowRename));
        OnPropertyChanged(nameof(ShowBox));
    }

    [RelayCommand]
    private void AddCondition() => Conditions.Add(new ConditionRowViewModel { Field = ConditionField.NameContains });

    [RelayCommand]
    private void RemoveCondition(ConditionRowViewModel? row)
    {
        if (row != null && Conditions.Count > 1) Conditions.Remove(row);
    }

    [RelayCommand]
    private void BrowseTarget()
    {
        var folder = Views.InputDialog.PickFolder();
        if (folder != null) ActionTarget = folder;
    }

    [RelayCommand]
    private void BrowseScope()
    {
        var folder = Views.InputDialog.PickFolder();
        if (folder != null) ScopeFolder = folder;
    }

    /// <summary>Validates and copies the editor state into the rule. Returns false with <see cref="Error"/> set.</summary>
    public bool TryApply()
    {
        var conditions = Conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value)).ToList();
        if (string.IsNullOrWhiteSpace(Name)) { Error = Loc.T("S.Rule.ErrName"); return false; }
        if (conditions.Count == 0) { Error = Loc.T("S.Rule.ErrConditions"); return false; }
        if (ActionType == RuleActionType.MoveTo && string.IsNullOrWhiteSpace(ActionTarget)) { Error = Loc.T("S.Rule.ErrTarget"); return false; }
        if (ActionType == RuleActionType.Rename && string.IsNullOrWhiteSpace(RenameTo)) { Error = Loc.T("S.Rule.ErrRename"); return false; }
        if (ActionType == RuleActionType.AddToBox && BoxId <= 0) { Error = Loc.T("S.Rule.ErrBox"); return false; }
        foreach (var c in conditions.Where(c => c.Field == ConditionField.NameRegex))
        {
            try { _ = new System.Text.RegularExpressions.Regex(c.Value); }
            catch (ArgumentException) { Error = Loc.T("S.Rule.ErrRegex"); return false; }
        }
        _rule.Name = Name.Trim();
        _rule.Enabled = Enabled;
        _rule.Match = MatchAll ? MatchMode.All : MatchMode.Any;
        _rule.TargetKind = TargetKind;
        _rule.Conditions = conditions.Select(c => new RuleCondition(c.Field, c.Value.Trim())).ToList();
        _rule.Action = new RuleAction
        {
            Type = ActionType,
            Target = ActionType switch
            {
                RuleActionType.MoveTo => ActionTarget.Trim(),
                RuleActionType.AddToBox => BoxId.ToString(),
                _ => "",
            },
            RenameTo = ShowRename && !string.IsNullOrWhiteSpace(RenameTo) ? RenameTo.Trim() : null,
        };
        _rule.CooldownDays = Math.Max(0, (int)Math.Round(CooldownDays));
        _rule.StopProcessing = StopProcessing;
        _rule.ScopeFolder = string.IsNullOrWhiteSpace(ScopeFolder) ? null : ScopeFolder.Trim();
        _rule.OverrideExtensionWhitelist = OverrideWhitelist;
        Error = null;
        return true;
    }

    /// <summary>The rule exactly as it is being edited (nothing saved or validated): what the test box evaluates.</summary>
    public TidyRule Draft() => new()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim(),
        Enabled = true,
        Match = MatchAll ? MatchMode.All : MatchMode.Any,
        TargetKind = TargetKind,
        Conditions = Conditions.Where(c => !string.IsNullOrWhiteSpace(c.Value)).Select(c => new RuleCondition(c.Field, c.Value.Trim())).ToList(),
        Action = new RuleAction
        {
            Type = ActionType,
            Target = ActionType switch
            {
                RuleActionType.MoveTo => ActionTarget.Trim(),
                RuleActionType.AddToBox => BoxId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                _ => "",
            },
            RenameTo = ShowRename && !string.IsNullOrWhiteSpace(RenameTo) ? RenameTo.Trim() : null,
        },
        CooldownDays = Math.Max(0, (int)Math.Round(CooldownDays)),
        StopProcessing = StopProcessing,
        ScopeFolder = string.IsNullOrWhiteSpace(ScopeFolder) ? null : ScopeFolder.Trim(),
        OverrideExtensionWhitelist = OverrideWhitelist,
    };

    /// <summary>Raised whenever anything of the rule changes (fields, conditions), for the live test box.</summary>
    public event EventHandler? DraftChanged;

    private void HookDraftChanges()
    {
        PropertyChanged += (_, _) => DraftChanged?.Invoke(this, EventArgs.Empty);
        void Hook(ConditionRowViewModel row) => row.PropertyChanged += (_, _) => DraftChanged?.Invoke(this, EventArgs.Empty);
        foreach (var row in Conditions) Hook(row);
        Conditions.CollectionChanged += (_, e) =>
        {
            foreach (var row in e.NewItems?.OfType<ConditionRowViewModel>() ?? Enumerable.Empty<ConditionRowViewModel>()) Hook(row);
            DraftChanged?.Invoke(this, EventArgs.Empty);
        };
    }
}
