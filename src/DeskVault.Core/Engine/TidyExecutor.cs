using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.Core.Engine;

public sealed class TidyPlanItem
{
    public string SourcePath { get; init; } = "";
    public string? DestinationPath { get; set; }
    public RuleActionType ActionType { get; init; }
    public string RuleName { get; init; } = "";
    public long RuleId { get; init; }
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public bool IsSelected { get; set; } = true;
    public List<long> AddToBoxIds { get; } = new();

    public string Name => Path.GetFileName(SourcePath.TrimEnd('\\', '/'));
}

public sealed class TidyPlanOptions
{
    public bool ApplyCooldown { get; init; } = true;
    public DateTime Now { get; init; } = DateTime.Now;
    /// <summary>Paths that must never be touched (folder-portal targets, the archive root, ...).</summary>
    public IReadOnlyCollection<string> ProtectedPaths { get; init; } = Array.Empty<string>();
}

public sealed record UndoResult(int Restored, int Failed, IReadOnlyList<string> Messages);

/// <summary>Builds dry-run plans, executes them, records history and performs batch / single undo.</summary>
public sealed class TidyExecutor
{
    private readonly IHistoryStore _store;
    private readonly IRecycleBin _recycleBin;
    private readonly IFileLockChecker _lockChecker;
    private readonly IShelfLinker? _linker;

    public TidyExecutor(IHistoryStore store, IRecycleBin recycleBin, IFileLockChecker lockChecker, IShelfLinker? linker = null)
    {
        _store = store;
        _recycleBin = recycleBin;
        _lockChecker = lockChecker;
        _linker = linker;
    }

    // ------------------------------------------------------------------ planning

    public List<TidyPlanItem> BuildPlan(IEnumerable<string> roots, IReadOnlyList<TidyRule> rules, AppSettings settings, TidyPlanOptions options)
    {
        var plan = new List<TidyPlanItem>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ctx = new RuleEvaluationContext { Now = options.Now, ApplyCooldown = options.ApplyCooldown, Settings = settings };
        var protectedPaths = options.ProtectedPaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (!string.IsNullOrWhiteSpace(settings.ArchiveRoot)) protectedPaths.Add(settings.ArchiveRoot);

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root) || DataPaths.IsPublicDesktop(root)) continue;
            IEnumerable<string> entries;
            try { entries = Directory.EnumerateFileSystemEntries(root).ToList(); }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            foreach (var entry in entries)
            {
                if (IsProtectedPath(entry, protectedPaths)) continue;
                var candidate = FileCandidate.TryCreate(entry);
                if (candidate == null) continue;
                var matches = RuleEvaluator.Evaluate(candidate, rules, ctx);
                if (matches.Count == 0) continue;
                var item = CreatePlanItem(candidate, matches, settings, reserved);
                if (item != null) plan.Add(item);
            }
        }
        return plan;
    }

    private static bool IsProtectedPath(string entry, IEnumerable<string> protectedPaths)
    {
        var full = Path.GetFullPath(entry).TrimEnd('\\', '/');
        foreach (var p in protectedPaths)
        {
            string prot;
            try { prot = Path.GetFullPath(p).TrimEnd('\\', '/'); }
            catch (Exception) { continue; }
            if (string.Equals(full, prot, StringComparison.OrdinalIgnoreCase)) return true;
            // The entry is an ancestor of a protected path (e.g. the archive root lives inside this folder).
            if (prot.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static TidyPlanItem? CreatePlanItem(FileCandidate candidate, IReadOnlyList<RuleMatch> matches, AppSettings settings, ISet<string> reserved)
    {
        var changing = matches.FirstOrDefault(m => m.Action.Type != RuleActionType.AddToBox);
        var boxIds = matches.Where(m => m.Action.Type == RuleActionType.AddToBox)
            .Select(m => long.TryParse(m.Action.Target, out var id) ? id : 0)
            .Where(id => id > 0)
            .ToList();
        var primary = changing ?? matches[0];
        var tctx = FilenameTemplateResolver.ContextFor(candidate, settings.ArchiveRoot);

        string? destination = null;
        switch (primary.Action.Type)
        {
            case RuleActionType.MoveTo:
            {
                if (string.IsNullOrWhiteSpace(primary.Action.Target)) return null;
                var folder = FilenameTemplateResolver.ResolveFolder(primary.Action.Target, tctx);
                // Fully qualified only: an empty archive root turns "{ArchiveRoot}\Docs" into "\Docs" on the current drive.
                if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return null;
                var name = string.IsNullOrWhiteSpace(primary.Action.RenameTo)
                    ? candidate.Name
                    : FilenameTemplateResolver.ResolveFileName(primary.Action.RenameTo!, tctx);
                var desired = Path.Combine(folder, name);
                if (DataPaths.PathEquals(desired, candidate.FullPath)) return null;
                destination = PathConflictResolver.GetUniquePath(desired, reserved);
                reserved.Add(destination);
                break;
            }
            case RuleActionType.Rename:
            {
                if (string.IsNullOrWhiteSpace(primary.Action.RenameTo)) return null;
                var name = FilenameTemplateResolver.ResolveFileName(primary.Action.RenameTo!, tctx);
                var desired = Path.Combine(candidate.ParentFolder, name);
                if (DataPaths.PathEquals(desired, candidate.FullPath)) return null;
                destination = PathConflictResolver.GetUniquePath(desired, reserved);
                reserved.Add(destination);
                break;
            }
            case RuleActionType.Recycle:
            case RuleActionType.AddToBox:
                break;
        }

        var item = new TidyPlanItem
        {
            SourcePath = candidate.FullPath,
            DestinationPath = destination,
            ActionType = primary.Action.Type,
            RuleName = string.Join(" + ", matches.Select(m => m.Rule.Name).Distinct()),
            RuleId = primary.Rule.Id,
            IsDirectory = candidate.IsDirectory,
            Size = candidate.Size,
            Modified = candidate.Modified,
        };
        item.AddToBoxIds.AddRange(boxIds);
        if (primary.Action.Type == RuleActionType.AddToBox && boxIds.Count == 0) return null;
        return item;
    }

    // ------------------------------------------------------------------ execution

    public HistoryBatch Execute(IEnumerable<TidyPlanItem> plan, HistorySource source, string? description = null)
    {
        var selected = plan.Where(p => p.IsSelected).ToList();
        var batch = new HistoryBatch
        {
            Source = source,
            CreatedAt = DateTime.Now,
            Description = description ?? CoreText.Format(source == HistorySource.AutoTidy ? "Batch.AutoTidy" : "Batch.ManualTidy", selected.Count),
        };
        var links = new LinkWork();
        foreach (var item in selected)
        {
            switch (item.ActionType)
            {
                case RuleActionType.MoveTo:
                case RuleActionType.Rename:
                    var moveEntry = DoMove(item.SourcePath, item.DestinationPath!, item.IsDirectory,
                        item.ActionType == RuleActionType.Rename ? HistoryOp.Rename : HistoryOp.Move, item.RuleName, links);
                    batch.Entries.Add(moveEntry);
                    if (moveEntry.Status == HistoryEntryStatus.Done)
                        foreach (var boxId in item.AddToBoxIds) batch.Entries.Add(DoAddToBox(boxId, moveEntry.DestPath!, item.RuleName, links));
                    break;
                case RuleActionType.Recycle:
                    batch.Entries.Add(DoRecycle(item.SourcePath, item.IsDirectory, item.RuleName));
                    break;
                case RuleActionType.AddToBox:
                    foreach (var boxId in item.AddToBoxIds) batch.Entries.Add(DoAddToBox(boxId, item.SourcePath, item.RuleName, links));
                    break;
            }
        }
        return Store(batch, links);
    }

    /// <summary>
    /// Shelf reference changes that follow the files (relinks, add-to-box), collected while the files are moved and
    /// written afterwards together with the history: the file work never holds the database, and one transaction
    /// stores everything.
    /// </summary>
    private sealed class LinkWork
    {
        public List<Action> Writes { get; } = new();
        public List<HistoryEntry> AddToBox { get; } = new();
    }

    private HistoryBatch Store(HistoryBatch batch, LinkWork links)
    {
        void Write()
        {
            foreach (var write in links.Writes) write();
            if (batch.Entries.Count > 0) _store.SaveBatch(batch);
        }
        if (links.Writes.Count == 0 || _linker == null)
        {
            Write();
            return batch;
        }
        try
        {
            _linker.RunInTransaction(Write);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The references could not be written (rolled back): the history still records every moved file, so the
            // batch can be undone; the add-to-box entries say they were not added.
            AppLogger.Warn("Shelf references were not updated after a batch", ex);
            foreach (var entry in links.AddToBox) Skip(entry, CoreText.Get("Msg.BoxLinkFailed"));
            if (batch.Entries.Count > 0) _store.SaveBatch(batch);
        }
        return batch;
    }

    /// <summary>Drag &amp; drop onto a folder: move (or copy) external files into it with history.</summary>
    public HistoryBatch MoveOrCopyInto(IEnumerable<string> paths, string targetFolder, bool copy, HistorySource source = HistorySource.DragDrop)
    {
        var batch = new HistoryBatch
        {
            Source = source,
            Description = CoreText.Format(copy ? "Batch.DragCopy" : "Batch.DragMove", Path.GetFileName(targetFolder.TrimEnd('\\', '/'))),
        };
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var links = new LinkWork();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var full = Path.GetFullPath(path).TrimEnd('\\', '/');
            // Ignore drops of a folder onto itself / into its own subtree, and no-op moves.
            var targetFull = Path.GetFullPath(targetFolder).TrimEnd('\\', '/');
            if (string.Equals(full, targetFull, StringComparison.OrdinalIgnoreCase)
                || targetFull.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
            if (!copy && DataPaths.PathEquals(Path.GetDirectoryName(full), targetFull)) continue;
            var isDir = Directory.Exists(full);
            var dest = PathConflictResolver.GetUniquePath(Path.Combine(targetFull, Path.GetFileName(full)), reserved);
            reserved.Add(dest);
            batch.Entries.Add(copy ? DoCopy(full, dest, isDir) : DoMove(full, dest, isDir, HistoryOp.Move, null, links));
        }
        return Store(batch, links);
    }

    public HistoryBatch RecyclePaths(IEnumerable<string> paths, HistorySource source, string description)
    {
        var batch = new HistoryBatch { Source = source, Description = description };
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            batch.Entries.Add(DoRecycle(path, Directory.Exists(path), null));
        if (batch.Entries.Count > 0) _store.SaveBatch(batch);
        return batch;
    }

    public HistoryBatch MovePathsToFolder(IEnumerable<string> paths, string folder, HistorySource source, string description)
    {
        var batch = new HistoryBatch { Source = source, Description = description };
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var links = new LinkWork();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dest = PathConflictResolver.GetUniquePath(Path.Combine(folder, Path.GetFileName(path.TrimEnd('\\', '/'))), reserved);
            reserved.Add(dest);
            batch.Entries.Add(DoMove(path, dest, Directory.Exists(path), HistoryOp.Move, null, links));
        }
        return Store(batch, links);
    }

    private HistoryEntry DoMove(string source, string plannedDest, bool isDir, HistoryOp op, string? rule, LinkWork links)
    {
        var entry = new HistoryEntry { Op = op, SourcePath = source, IsDirectory = isDir, RuleName = rule };
        entry.Size = isDir ? 0 : SizeOf(source);
        try
        {
            if (!PathConflictResolver.Exists(source))
                return Skip(entry, CoreText.Get("Msg.NotFound"));
            if (!isDir && _lockChecker.IsLocked(source))
                return Skip(entry, CoreText.Get("Msg.Locked"));
            var dest = PathConflictResolver.GetUniquePath(plannedDest);
            SafeFileMover.Move(source, dest);
            entry.DestPath = dest;
            entry.Status = HistoryEntryStatus.Done;
            if (_linker is { } linker) links.Writes.Add(() => linker.Relink(source, dest));
        }
        catch (UnauthorizedAccessException)
        {
            Skip(entry, CoreText.Get("Msg.AccessDenied"));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            entry.Status = HistoryEntryStatus.Failed;
            entry.Message = CoreText.Format("Msg.Error", ex.Message);
            AppLogger.Warn("Move failed: " + source, ex);
        }
        return entry;
    }

    private HistoryEntry DoCopy(string source, string plannedDest, bool isDir)
    {
        var entry = new HistoryEntry { Op = HistoryOp.Copy, SourcePath = source, IsDirectory = isDir };
        try
        {
            if (!PathConflictResolver.Exists(source)) return Skip(entry, CoreText.Get("Msg.NotFound"));
            var dest = PathConflictResolver.GetUniquePath(plannedDest);
            SafeFileMover.Copy(source, dest);
            entry.DestPath = dest;
            entry.Status = HistoryEntryStatus.Done;
        }
        catch (UnauthorizedAccessException)
        {
            Skip(entry, CoreText.Get("Msg.AccessDenied"));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            entry.Status = HistoryEntryStatus.Failed;
            entry.Message = CoreText.Format("Msg.Error", ex.Message);
        }
        return entry;
    }

    private HistoryEntry DoRecycle(string source, bool isDir, string? rule)
    {
        var entry = new HistoryEntry { Op = HistoryOp.Recycle, SourcePath = source, IsDirectory = isDir, RuleName = rule };
        entry.Size = isDir ? 0 : SizeOf(source);
        if (!PathConflictResolver.Exists(source)) return Skip(entry, CoreText.Get("Msg.NotFound"));
        if (!isDir && _lockChecker.IsLocked(source)) return Skip(entry, CoreText.Get("Msg.Locked"));
        if (_recycleBin.SendToRecycleBin(source, out var error))
        {
            entry.Status = HistoryEntryStatus.Done;
        }
        else
        {
            entry.Status = HistoryEntryStatus.Failed;
            entry.Message = error ?? CoreText.Get("Msg.RecycleFailed");
        }
        return entry;
    }

    /// <summary>The reference is added with the other shelf changes after the file work (see <see cref="Store"/>).</summary>
    private HistoryEntry DoAddToBox(long boxId, string path, string? rule, LinkWork links)
    {
        var entry = new HistoryEntry { Op = HistoryOp.AddToBox, SourcePath = path, BoxId = boxId, RuleName = rule };
        Skip(entry, CoreText.Get("Msg.BoxLinkFailed"));
        if (_linker is not { } linker) return entry;
        links.AddToBox.Add(entry);
        links.Writes.Add(() =>
        {
            if (!linker.AddReference(boxId, path)) return;
            entry.Status = HistoryEntryStatus.Done;
            entry.Message = null;
        });
        return entry;
    }

    private static HistoryEntry Skip(HistoryEntry entry, string message)
    {
        entry.Status = HistoryEntryStatus.Skipped;
        entry.Message = message;
        return entry;
    }

    /// <summary>Bytes of a file before it is moved or recycled (statistics); 0 when it cannot be read.</summary>
    private static long SizeOf(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }

    /// <summary>
    /// What the rules would do with <paramref name="candidate"/> (nothing is touched): the winning rule, its action
    /// and the expanded destination. Used by the rule test box.
    /// </summary>
    public static TidyPlanItem? Plan(FileCandidate candidate, IReadOnlyList<TidyRule> rules, AppSettings settings, DateTime now)
    {
        var matches = RuleEvaluator.Evaluate(candidate, rules, new RuleEvaluationContext { Now = now, ApplyCooldown = true, Settings = settings });
        return matches.Count == 0 ? null : CreatePlanItem(candidate, matches, settings, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ undo

    public UndoResult UndoBatch(long batchId)
    {
        var batch = _store.GetBatch(batchId);
        if (batch == null) return new UndoResult(0, 0, Array.Empty<string>());
        var restored = 0;
        var failed = 0;
        var messages = new List<string>();
        foreach (var entry in batch.Entries.Where(e => e.Status == HistoryEntryStatus.Done).Reverse())
        {
            if (UndoEntryCore(entry, out var message)) restored++;
            else
            {
                failed++;
                if (message != null) messages.Add($"{Path.GetFileName(entry.SourcePath)}: {message}");
            }
        }
        var remaining = batch.Entries.Count(e => e.Status == HistoryEntryStatus.Done);
        _store.SetBatchUndone(batchId, remaining == 0);
        return new UndoResult(restored, failed, messages);
    }

    public bool UndoEntry(long entryId, out string? message)
    {
        message = null;
        var entry = _store.GetEntry(entryId);
        if (entry == null || entry.Status != HistoryEntryStatus.Done) return false;
        var ok = UndoEntryCore(entry, out message);
        var batch = _store.GetBatch(entry.BatchId);
        if (batch != null) _store.SetBatchUndone(batch.Id, batch.Entries.All(e => e.Status != HistoryEntryStatus.Done));
        return ok;
    }

    /// <remarks>
    /// Each entry's references and history row are written right after its file is back, in one transaction: an undo
    /// that stops half-way (an error, a crash) never leaves the history saying a restored file is still archived.
    /// </remarks>
    private bool UndoEntryCore(HistoryEntry entry, out string? message)
    {
        message = null;
        try
        {
            Action? link = null;
            switch (entry.Op)
            {
                case HistoryOp.Move:
                case HistoryOp.Rename:
                {
                    if (entry.DestPath == null || !PathConflictResolver.Exists(entry.DestPath))
                    {
                        message = CoreText.Get("Msg.DestMissing");
                        return false;
                    }
                    var from = entry.DestPath;
                    var target = PathConflictResolver.GetRestorePath(entry.SourcePath);
                    SafeFileMover.Move(from, target);
                    if (_linker is { } linker) link = () => linker.Relink(from, target);
                    if (!DataPaths.PathEquals(target, entry.SourcePath)) entry.Message = target;
                    break;
                }
                case HistoryOp.Copy:
                {
                    if (entry.DestPath != null && PathConflictResolver.Exists(entry.DestPath)
                        && !_recycleBin.SendToRecycleBin(entry.DestPath, out var error))
                    {
                        message = error ?? CoreText.Get("Msg.RecycleFailed");
                        return false;
                    }
                    break;
                }
                case HistoryOp.Recycle:
                {
                    if (!_recycleBin.TryRestore(entry.SourcePath))
                    {
                        message = CoreText.Get("Msg.RestoreFromBin");
                        entry.Message = message;
                        _store.UpdateEntry(entry);
                        return false;
                    }
                    break;
                }
                case HistoryOp.AddToBox:
                {
                    if (entry.BoxId is { } boxId && _linker is { } linker) link = () => linker.RemoveReference(boxId, entry.SourcePath);
                    break;
                }
            }
            entry.Status = HistoryEntryStatus.Undone;
            void Write()
            {
                link?.Invoke();
                _store.UpdateEntry(entry);
            }
            if (link != null && _linker != null) _linker.RunInTransaction(Write);
            else Write();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            message = CoreText.Get("Msg.AccessDenied");
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
        {
            message = CoreText.Format("Msg.Error", ex.Message);
            AppLogger.Warn("Undo failed: " + entry.SourcePath, ex);
        }
        return false;
    }
}
