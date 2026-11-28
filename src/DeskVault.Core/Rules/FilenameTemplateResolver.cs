using System.Text;
using System.Text.RegularExpressions;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Rules;

/// <summary>
/// Expands path / name templates. Supported tokens: {ArchiveRoot}, {Desktop}, {Downloads}, {YYYY}, {MM}, {DD},
/// {YYYY-MM}, {YYYYMMDD}, {EXT}, {NAME}. Dates come from the file's last-write time.
/// </summary>
public static class FilenameTemplateResolver
{
    private static readonly Regex TokenRegex = new(@"\{([A-Za-z\-]+)\}", RegexOptions.Compiled);

    public sealed record Context(string ArchiveRoot, DateTime FileDate, string NameWithoutExtension, string Extension)
    {
        public string? Desktop { get; init; }
        public string? Downloads { get; init; }
    }

    public static Context ContextFor(FileCandidate candidate, string archiveRoot) =>
        new(archiveRoot, candidate.Modified, candidate.NameWithoutExtension, candidate.IsDirectory ? "" : candidate.Extension)
        {
            Desktop = DataPaths.UserDesktop,
            Downloads = DataPaths.Downloads,
        };

    public static string Expand(string template, Context ctx)
    {
        if (string.IsNullOrEmpty(template)) return template;
        var ext = ctx.Extension.TrimStart('.');
        return TokenRegex.Replace(template, m =>
        {
            var token = m.Groups[1].Value;
            return token.ToUpperInvariant() switch
            {
                "ARCHIVEROOT" => ctx.ArchiveRoot,
                "DESKTOP" => ctx.Desktop ?? DataPaths.UserDesktop,
                "DOWNLOADS" => ctx.Downloads ?? DataPaths.Downloads,
                "YYYY" => ctx.FileDate.ToString("yyyy"),
                "MM" => ctx.FileDate.ToString("MM"),
                "DD" => ctx.FileDate.ToString("dd"),
                "YYYY-MM" => ctx.FileDate.ToString("yyyy-MM"),
                "YYYYMMDD" => ctx.FileDate.ToString("yyyyMMdd"),
                "EXT" => string.IsNullOrEmpty(ext) ? CoreText.Get("Ext.Other") : ext.ToUpperInvariant(),
                "NAME" => ctx.NameWithoutExtension,
                _ => m.Value,
            };
        });
    }

    /// <summary>Expands a folder template and makes it an absolute, sanitised path.</summary>
    public static string ResolveFolder(string template, Context ctx)
    {
        var expanded = Expand(template, ctx);
        expanded = Environment.ExpandEnvironmentVariables(expanded);
        return SanitizePath(expanded);
    }

    /// <summary>Expands a file-name template; keeps the original extension when the template omits one.</summary>
    public static string ResolveFileName(string template, Context ctx)
    {
        var name = SanitizeFileName(Expand(template, ctx));
        if (string.IsNullOrWhiteSpace(name)) name = ctx.NameWithoutExtension;
        if (!string.IsNullOrEmpty(ctx.Extension) && !name.EndsWith(ctx.Extension, StringComparison.OrdinalIgnoreCase))
            name += ctx.Extension;
        return name;
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name) sb.Append(invalid.Contains(ch) ? '_' : ch);
        return sb.ToString().Trim().TrimEnd('.');
    }

    public static string SanitizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        var root = Path.GetPathRoot(path) ?? "";
        var rest = path[root.Length..];
        var segments = rest.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(SanitizeFileName);
        return Path.Combine(new[] { root }.Concat(segments).ToArray());
    }
}
