using System.Globalization;
using System.Windows.Controls;
using DeskVault.App.Services;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.App.Controls;

/// <summary>
/// The rule test box: a file name, size (MB) and age (days) typed by the user, evaluated like the tidy engine would on
/// the desktop. Shows the winning rule, what it does and the expanded destination; nothing is touched.
/// </summary>
public partial class RuleTestBox : UserControl
{
    public RuleTestBox() => InitializeComponent();

    /// <summary>The rules to test against (all saved rules, or the rule being edited).</summary>
    public Func<IReadOnlyList<TidyRule>>? Rules { get; set; }

    /// <summary>Fills the inputs (sandbox walkthrough, examples).</summary>
    public void Set(string name, double sizeMb, double ageDays)
    {
        NameBox.Text = name;
        SizeBox.Text = sizeMb.ToString(CultureInfo.InvariantCulture);
        AgeBox.Text = ageDays.ToString(CultureInfo.InvariantCulture);
        Evaluate();
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e)
    {
        ShowUnit(SizeBox, SizeUnit);
        ShowUnit(AgeBox, AgeUnit);
        Evaluate();
    }

    /// <summary>The unit appears after a typed number; while empty, the placeholder names the field.</summary>
    private static void ShowUnit(TextBox? box, TextBlock? unit)
    {
        if (box != null && unit != null) unit.Visibility = box.Text.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    private static double Number(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var v) || double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
            ? Math.Max(0, v)
            : 0;

    public void Evaluate()
    {
        if (!IsInitialized || Rules == null) return;
        RuleTestResult result;
        try
        {
            var bytes = (long)Math.Min(Number(SizeBox.Text) * 1024 * 1024, long.MaxValue / 2.0);
            result = RuleTester.Test(Rules(), AppHost.Current.Settings, NameBox.Text, bytes, Number(AgeBox.Text), DateTime.Now);
        }
        catch (ArgumentException)
        {
            // An unfinished regular expression in the rule being edited.
            Show(Loc.T("S.RuleTest.BadRegex"), matched: false);
            return;
        }
        switch (result.Outcome)
        {
            case RuleTestOutcome.Empty:
                Show("", matched: false);
                break;
            case RuleTestOutcome.Match:
                var what = result.Action switch
                {
                    RuleActionType.MoveTo => Loc.F("S.RuleTest.MoveTo", result.Destination ?? ""),
                    RuleActionType.Rename => Loc.F("S.RuleTest.Rename", System.IO.Path.GetFileName(result.Destination ?? "")),
                    RuleActionType.Recycle => Loc.T("S.RuleTest.Recycle"),
                    _ => Loc.T("S.RuleTest.AddToBox"),
                };
                Show(Loc.F("S.RuleTest.Match", result.RuleName ?? "", what), matched: true);
                break;
            case RuleTestOutcome.Protected:
                Show(Loc.T("S.RuleTest.Protected"), matched: false);
                break;
            case RuleTestOutcome.Temporary:
                Show(Loc.T("S.RuleTest.Temporary"), matched: false);
                break;
            default:
                Show(Loc.T("S.RuleTest.NoMatch"), matched: false);
                break;
        }
    }

    private void Show(string text, bool matched)
    {
        ResultText.Text = text;
        ResultText.SetResourceReference(TextBlock.ForegroundProperty, matched ? "DV.Accent" : "DV.TextSecondary");
    }
}
