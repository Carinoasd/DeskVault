using DeskVault.App.ViewModels;
using DeskVault.App.Views;
using DeskVault.Core.Models;
using DeskVault.Core.Search;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// The Alt+Q rows that are not files: "= expression" for the calculator, "&gt; text" for commands, and engineer
/// conversions ("0x1F", "0b1010", "512 GB", "4096 MB") shown above the search results.
/// </summary>
public static class QuickRows
{
    private const string CalcGlyph = "\uE8EF";
    private const string ConvertGlyph = "\uE8AB";

    /// <summary>"=" and "&gt;" queries show only their own rows (no file search).</summary>
    public static bool IsOwnMode(string? query)
    {
        var q = query?.TrimStart() ?? "";
        return q.StartsWith('=') || q.StartsWith('>');
    }

    public static List<QuickRow> For(string? query)
    {
        var q = query?.Trim() ?? "";
        var rows = new List<QuickRow>();
        if (q.StartsWith('='))
        {
            var expression = q[1..].Trim();
            if (expression.Length == 0) return rows;
            var result = Calculator.Evaluate(expression);
            rows.Add(result.Ok
                ? new QuickRow(QuickRowKind.Calculator, "= " + result.Text, expression, Loc.T("S.Calc.Badge"), CalcGlyph, result.Text.Replace(",", ""))
                : new QuickRow(QuickRowKind.Message, Loc.T(ErrorKey(result.Error)), expression, Loc.T("S.Calc.Badge"), CalcGlyph));
            return rows;
        }
        if (q.StartsWith('>')) return Commands(q[1..].Trim());
        foreach (var c in NumberConversions.Bases(q) ?? NumberConversions.Sizes(q) ?? Array.Empty<ConversionRow>())
            rows.Add(new QuickRow(QuickRowKind.Conversion, c.Text, c.Label, Loc.T("S.Calc.Convert"), ConvertGlyph, c.Text.Replace(",", "")));
        return rows;
    }

    private static string ErrorKey(Calculator.Error error) => error switch
    {
        Calculator.Error.DivideByZero => "S.Calc.Err.DivideByZero",
        Calculator.Error.Overflow => "S.Calc.Err.Overflow",
        Calculator.Error.TooDeep => "S.Calc.Err.TooDeep",
        Calculator.Error.TooLong => "S.Calc.Err.TooLong",
        _ => "S.Calc.Err.Syntax",
    };

    /// <summary>Name key, glyph, extra search words (English and pinyin-free synonyms) and the action.</summary>
    private static readonly (string Key, string Glyph, string Words, Action Run)[] CommandList =
    {
        ("S.Cmd.Lock", "\uE72E", "lock computer screen", () => SessionCommands.Lock()),
        ("S.Cmd.EmptyBin", "\uE74D", "empty recycle bin trash", () => ShelfCommands.EmptyRecycleBin(null)),
        ("S.Cmd.TidyPreview", "\uE8B3", "tidy clean up preview", DryRunPreviewDialog.ShowSuggested),
        ("S.Cmd.Theme", "\uE790", "theme dark light mode", ToggleTheme),
        ("S.Cmd.Quiet", "\uE708", "quiet do not disturb focus dnd", () => AppHost.Current.Quiet?.ToggleManual()),
        ("S.Cmd.Archive", "\uE8B7", "open archive folder", OpenArchive),
        ("S.Cmd.RefreshIcons", "\uE72C", "refresh reload icons", RefreshIcons),
    };

    /// <summary>The commands whose name (any language, pinyin initials) or English words match.</summary>
    private static List<QuickRow> Commands(string filter)
    {
        var scored = new List<(QuickRow Row, double Score)>();
        foreach (var (key, glyph, words, run) in CommandList)
        {
            var name = Loc.T(key);
            var score = filter.Length == 0
                ? 100
                : Math.Max(SearchMatcher.Score(filter, name), words.Split(' ').Max(w => SearchMatcher.Score(filter, w)));
            if (score < 45) continue;
            scored.Add((new QuickRow(QuickRowKind.Command, name, "", Loc.T("S.Cmd.Badge"), glyph, Run: run), score));
        }
        return scored.OrderByDescending(s => s.Score).Select(s => s.Row).ToList();
    }

    private static void ToggleTheme()
    {
        var s = AppHost.Current.Settings;
        s.Theme = ThemeService.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        ThemeService.ApplyTheme(s.Theme);
        AppHost.Current.SaveSettings();
    }

    private static void OpenArchive()
    {
        if (AppHost.Current.EnsureArchiveRoot()) ShellActions.OpenFolder(AppHost.Current.Settings.ArchiveRoot);
    }

    private static void RefreshIcons()
    {
        AppHost.Current.Icons.InvalidateAll();
        AppHost.Current.Shelves?.ReloadIcons();
    }
}
