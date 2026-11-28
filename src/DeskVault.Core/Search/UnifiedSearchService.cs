using DeskVault.Core.Models;

namespace DeskVault.Core.Search;

public enum SearchSourceKind { Shelf = 0, Desktop = 1, Archive = 2, Workspace = 3 }

public sealed record SearchCandidate(string Path, string Name, string? Alias, SearchSourceKind Source, bool IsDirectory, bool RunAsAdmin = false, long ShelfItemId = 0);

public sealed record SearchResult(SearchCandidate Candidate, double Score, double MatchScore);

public interface ISearchSource
{
    IEnumerable<SearchCandidate> GetCandidates();
}

public sealed class ShelfSearchSource : ISearchSource
{
    private readonly Func<IEnumerable<ShelfItem>> _items;
    public ShelfSearchSource(Func<IEnumerable<ShelfItem>> items) => _items = items;

    public IEnumerable<SearchCandidate> GetCandidates() =>
        _items().Select(i => new SearchCandidate(i.Path, ShelfItem.DisplayNameFor(i.Path), i.Alias, SearchSourceKind.Shelf,
            Directory.Exists(i.Path), i.RunAsAdmin, i.Id));
}

/// <summary>Workspace profiles: typing a workspace name starts it from the search bar.</summary>
public sealed class WorkspaceSearchSource : ISearchSource
{
    public const string Scheme = "workspace://";
    private readonly Func<IEnumerable<WorkspaceProfile>> _profiles;
    public WorkspaceSearchSource(Func<IEnumerable<WorkspaceProfile>> profiles) => _profiles = profiles;

    public static string PathFor(long id) => Scheme + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool TryGetId(string? path, out long id)
    {
        id = 0;
        return path != null && path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
                            && long.TryParse(path[Scheme.Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out id);
    }

    public IEnumerable<SearchCandidate> GetCandidates() =>
        _profiles().Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .Select(p => new SearchCandidate(PathFor(p.Id), p.Name, null, SearchSourceKind.Workspace, false));
}

/// <summary>Top-level entries of folders such as the desktop.</summary>
public sealed class DirectorySearchSource : ISearchSource
{
    private readonly Func<IEnumerable<string>> _folders;
    public DirectorySearchSource(Func<IEnumerable<string>> folders) => _folders = folders;

    public IEnumerable<SearchCandidate> GetCandidates()
    {
        foreach (var folder in _folders())
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
            List<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(folder).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var e in entries)
            {
                var name = Path.GetFileName(e);
                if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                yield return new SearchCandidate(e, ShelfItem.DisplayNameFor(e), null, SearchSourceKind.Desktop, Directory.Exists(e));
            }
        }
    }
}

/// <summary>Files that were archived by DeskVault and still exist at their new location.</summary>
public sealed class ArchivedFilesSearchSource : ISearchSource
{
    private readonly Func<IEnumerable<string>> _archivedPaths;
    public ArchivedFilesSearchSource(Func<IEnumerable<string>> archivedPaths) => _archivedPaths = archivedPaths;

    public IEnumerable<SearchCandidate> GetCandidates()
    {
        foreach (var p in _archivedPaths())
        {
            var isDir = Directory.Exists(p);
            if (!isDir && !File.Exists(p)) continue;
            yield return new SearchCandidate(p, ShelfItem.DisplayNameFor(p), null, SearchSourceKind.Archive, isDir);
        }
    }
}

/// <summary>Searches shelf tools, desktop entries and archived files with pinyin + fuzzy matching and frecency ranking.</summary>
public sealed class UnifiedSearchService
{
    private readonly IReadOnlyList<ISearchSource> _sources;
    private readonly Func<string, UsageRecord?> _usage;
    private readonly Func<DateTime> _clock;
    private readonly object _gate = new();
    private List<SearchCandidate>? _cache;

    public UnifiedSearchService(IEnumerable<ISearchSource> sources, Func<string, UsageRecord?>? usage = null, Func<DateTime>? clock = null)
    {
        _sources = sources.ToList();
        _usage = usage ?? (_ => null);
        _clock = clock ?? (() => DateTime.Now);
    }

    /// <summary>Drops the candidate cache; call when the search window opens.</summary>
    public void Invalidate()
    {
        lock (_gate) _cache = null;
    }

    public IReadOnlyList<SearchCandidate> Candidates
    {
        get
        {
            lock (_gate)
            {
                if (_cache != null) return _cache;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var list = new List<SearchCandidate>();
                foreach (var source in _sources)
                {
                    IEnumerable<SearchCandidate> items;
                    try { items = source.GetCandidates().ToList(); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                    foreach (var c in items)
                        if (seen.Add(c.Path)) list.Add(c);
                }
                _cache = list;
                return list;
            }
        }
    }

    public IReadOnlyList<SearchResult> Search(string query, int max = 30)
    {
        var q = (query ?? "").Trim();
        var now = _clock();
        var candidates = Candidates;
        if (q.Length == 0)
        {
            // Empty query: most used shelf items first.
            return candidates
                .Select(c => new SearchResult(c, FrecencyRanker.Boost(_usage(c.Path), now) + (c.Source == SearchSourceKind.Shelf ? 1 : 0), 0))
                .Where(r => r.Score > 0)
                .OrderByDescending(r => r.Score)
                .ThenBy(r => r.Candidate.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(max)
                .ToList();
        }
        var results = new List<SearchResult>();
        foreach (var c in candidates)
        {
            var aliasScore = string.IsNullOrWhiteSpace(c.Alias) ? 0 : SearchMatcher.Score(q, c.Alias);
            var match = Math.Max(SearchMatcher.Score(q, c.Name), aliasScore > 0 ? aliasScore + 2 : 0);
            if (match <= 0) continue;
            var sourceBonus = c.Source switch { SearchSourceKind.Workspace => 7, SearchSourceKind.Shelf => 6, SearchSourceKind.Desktop => 3, _ => 0 };
            results.Add(new SearchResult(c, match + sourceBonus + FrecencyRanker.Boost(_usage(c.Path), now), match));
        }
        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Candidate.Name.Length)
            .Take(max)
            .ToList();
    }
}

public static class SearchMatcher
{
    /// <summary>0 = no match; higher is better.</summary>
    public static double Score(string query, string text)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(text)) return 0;
        var q = query.ToLowerInvariant();
        var t = text.ToLowerInvariant();
        if (t == q) return 100;
        if (t.StartsWith(q, StringComparison.Ordinal)) return 90;
        var idx = t.IndexOf(q, StringComparison.Ordinal);
        if (idx > 0)
        {
            var boundary = !char.IsLetterOrDigit(t[idx - 1]) || char.IsUpper(text[idx]);
            return boundary ? 80 : 70;
        }
        var compactQuery = q.Replace(" ", "");
        var key = PinyinHelper.GetKey(text);
        if (key.Initials.Length > 0 && compactQuery.Length > 0)
        {
            if (key.Initials.StartsWith(compactQuery, StringComparison.Ordinal)) return 65;
            if (key.Initials.Contains(compactQuery, StringComparison.Ordinal)) return 55;
        }
        if (key.Full.Length > 0 && compactQuery.Length >= 2)
        {
            if (key.Full.StartsWith(compactQuery, StringComparison.Ordinal)) return 50;
            if (key.Full.Contains(compactQuery, StringComparison.Ordinal)) return 45;
        }
        if (compactQuery.Length >= 2 && IsSubsequence(compactQuery, t.Replace(" ", ""))) return 20;
        if (compactQuery.Length >= 2 && IsSubsequence(compactQuery, key.Full)) return 15;
        return 0;
    }

    public static bool IsSubsequence(string query, string text)
    {
        var i = 0;
        foreach (var ch in text)
        {
            if (i < query.Length && query[i] == ch) i++;
            if (i == query.Length) return true;
        }
        return i == query.Length;
    }
}
