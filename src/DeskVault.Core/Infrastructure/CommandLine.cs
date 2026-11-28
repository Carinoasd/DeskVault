using System.Text;

namespace DeskVault.Core.Infrastructure;

/// <summary>Safe command-line construction for "open these files with this tool".</summary>
public static class CommandLine
{
    private static readonly char[] CmdExpansionChars = { '%', '!', '"', '\r', '\n', '^' };

    /// <summary>
    /// Batch files (and shortcuts, which may point to one) are parsed by cmd.exe: every argument is
    /// double-quoted (so &amp; | &lt; &gt; stay literal) and paths containing characters cmd still expands
    /// inside quotes (% ! ^ ") are refused. Other targets use CommandLineToArgvW quoting.
    /// </summary>
    public static bool TryBuildArguments(string target, IReadOnlyList<string> args, out string arguments)
    {
        if (IsCmdInterpreted(target))
        {
            arguments = "";
            if (args.Any(a => a.IndexOfAny(CmdExpansionChars) >= 0)) return false;
            arguments = string.Join(" ", args.Select(a => "\"" + TrimTrailingSlash(a) + "\""));
            return true;
        }
        arguments = QuoteArguments(args);
        return true;
    }

    private static string TrimTrailingSlash(string path)
    {
        var trimmed = path.TrimEnd('\\');
        return trimmed.EndsWith(':') ? trimmed + "\\." : trimmed;
    }

    public static bool IsCmdInterpreted(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".bat" or ".cmd" or ".lnk" or ".btm"
               || string.Equals(Path.GetFileName(path), "cmd.exe", StringComparison.OrdinalIgnoreCase);
    }

    public static string QuoteArguments(IEnumerable<string> args)
    {
        var sb = new StringBuilder();
        foreach (var a in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(Quote(a));
        }
        return sb.ToString();
    }

    /// <summary>CommandLineToArgvW-compatible quoting.</summary>
    public static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '&', '|', '<', '>', '^', '%', '!', '(', ')' }) < 0) return arg;
        var sb = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') { sb.Append('\\', backslashes * 2 + 1).Append('"'); backslashes = 0; continue; }
            sb.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }
        sb.Append('\\', backslashes * 2).Append('"');
        return sb.ToString();
    }
}
