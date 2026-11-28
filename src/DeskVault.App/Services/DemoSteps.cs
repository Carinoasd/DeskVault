using DeskVault.App.ViewModels;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Scripted UI walkthrough for <c>--capture … --demo</c>. Only ever registered when the process is
/// sandboxed (DESKVAULT_DESKTOP points to a test folder), so it can never act on the real desktop.
/// </summary>
public static class DemoSteps
{
    public static void Register()
    {
        if (!DataPaths.IsSandboxed) return;
        DiagnosticsCapture.Steps.Add(("categorize", () =>
        {
            var vm = new CategorizeViewModel();
            vm.Load();
            vm.IncludeLooseFiles = true;
            vm.Apply();
        }));
        foreach (var step in Extra) DiagnosticsCapture.Steps.Add(step);
    }

    /// <summary>Further steps contributed by later features (dashboard pages, notes, drop shelf...).</summary>
    public static readonly List<(string Name, Action Step)> Extra = new();
}
