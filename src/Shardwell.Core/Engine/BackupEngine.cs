using System.Security;
using Shardwell.Core.Chunking;
using Shardwell.Core.Format;
using Shardwell.Core.Paths;
using Shardwell.Core.Storage;

namespace Shardwell.Core.Engine;

public sealed record BackupRequest
{
    public required IReadOnlyList<string> Sources { get; init; }

    public IReadOnlyList<string> Excludes { get; init; } = [];

    public IReadOnlyList<string> Tags { get; init; } = [];

    public bool Rescan { get; init; }

    public string Host { get; init; } = Environment.MachineName;
}

public sealed record BackupProgress(long Files, long Bytes, string Current);

public static class Backup
{
    public static Snapshot Run(Repository repository, BackupRequest request, IProgress<BackupProgress>? progress = null, CancellationToken cancellation = default)
    {
        var sources = SourceResolver.Resolve(request.Sources, repository.Location);
        var excludes = new ExcludeRules(request.Excludes);
        using var session = repository.OpenForWriting();
        session.Store.DeleteStagingLeftovers();
        using var writer = new BlobWriter(session.Store, repository.Keys, session.Index, repository.Config.PackTarget);
        var run = new BackupRun(session, writer, excludes, progress, cancellation);
        var parent = request.Rescan ? null : FindParent(session, request.Host, sources);
        var root = run.StoreSources(sources, parent);
        writer.Complete();
        cancellation.ThrowIfCancellationRequested();
        var document = new SnapshotDocument
        {
            Created = DateTime.UtcNow,
            Host = request.Host,
            Sources = sources,
            Tags = [.. request.Tags.Distinct()],
            Tree = root,
            Totals = run.Totals(writer.AddedBytes),
            Issues = run.Issues,
        };
        var id = SealedObjects.Write(session.Store, repository.Keys, ObjectKind.Snapshot, DocumentCodec.Encode(document));
        return new Snapshot(id, document);
    }

    private static Snapshot? FindParent(RepositorySession session, string host, IReadOnlyList<SnapshotSource> sources) =>
        session.ListSnapshots().LastOrDefault(snapshot => snapshot.Document.Host == host && snapshot.Document.Sources.SequenceEqual(sources));
}

internal static class SourceResolver
{
    public static IReadOnlyList<SnapshotSource> Resolve(IReadOnlyList<string> requested, string repositoryPath)
    {
        if (requested.Count == 0)
        {
            throw new ShardwellException("Name at least one folder to back up.");
        }

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return requested
            .Select(FolderRules.Normalize)
            .Distinct(FolderRules.Comparer)
            .Order(StringComparer.Ordinal)
            .Select(path => new SnapshotSource(UniqueName(Checked(path, repositoryPath), usedNames), path))
            .ToList();
    }

    private static string Checked(string path, string repositoryPath)
    {
        if (!Directory.Exists(path))
        {
            throw new ShardwellException($"The folder '{path}' does not exist.");
        }

        return FolderRules.IsSameOrInside(path, repositoryPath)
            ? throw new ShardwellException("The repository cannot back up its own folder.")
            : path;
    }

    private static string UniqueName(string path, HashSet<string> usedNames)
    {
        var leaf = Path.GetFileName(path);
        var name = leaf.Length > 0 ? leaf : new string(path.Where(char.IsLetterOrDigit).DefaultIfEmpty('_').ToArray());
        var candidate = name;
        for (var number = 2; !usedNames.Add(candidate); number++)
        {
            candidate = $"{name} ({number})";
        }

        return candidate;
    }
}

internal sealed class BackupRun(
    RepositorySession session,
    BlobWriter writer,
    ExcludeRules excludes,
    IProgress<BackupProgress>? progress,
    CancellationToken cancellation)
{
    private static readonly EnumerationOptions EveryEntry = new() { AttributesToSkip = 0, IgnoreInaccessible = false };

    private readonly ContentChunker chunker = new(session.Repository.Keys.GearTable, session.Repository.Config.Chunker);
    private readonly List<SnapshotIssue> issues = [];
    private long files;
    private long directories;
    private long links;
    private long bytes;
    private long unchangedFiles;

    public IReadOnlyList<SnapshotIssue> Issues => issues;

    public SnapshotTotals Totals(long addedBytes) => new(files, directories, links, bytes, unchangedFiles, addedBytes);

    public Id256 StoreSources(IReadOnlyList<SnapshotSource> sources, Snapshot? parent)
    {
        var previous = PreviousEntries(parent?.Document.Tree);
        var entries = sources
            .Select(source => StoreDirectory(new DirectoryInfo(source.Path), source.Name, source.Name, "", previous.GetValueOrDefault(source.Name), 1))
            .ToList();
        return StoreTree(entries);
    }

    private TreeEntry StoreDirectory(DirectoryInfo directory, string name, string displayPath, string relativePath, TreeEntry? previous, int depth)
    {
        directory.Refresh();
        directories++;
        var modified = directory.LastWriteTimeUtc;
        var attributes = directory.Attributes;
        var previousEntries = PreviousEntries(previous?.Tree);
        var entries = new List<TreeEntry>();
        foreach (var item in ListItems(directory, displayPath))
        {
            cancellation.ThrowIfCancellationRequested();
            var itemPath = SnapshotPath.Join(relativePath, item.Name);
            if (!IsExcluded(item, itemPath))
            {
                var stored = TryStoreItem(item, SnapshotPath.Join(displayPath, item.Name), itemPath, previousEntries.GetValueOrDefault(item.Name), depth);
                if (stored is not null)
                {
                    entries.Add(stored);
                }
            }
        }

        return new TreeEntry
        {
            Name = name,
            Kind = EntryKind.Directory,
            Modified = modified,
            ReadOnly = attributes.HasFlag(FileAttributes.ReadOnly),
            Hidden = attributes.HasFlag(FileAttributes.Hidden),
            Tree = StoreTree(entries),
        };
    }

    private TreeEntry? TryStoreItem(FileSystemInfo item, string displayPath, string relativePath, TreeEntry? previous, int depth)
    {
        if (!NameRules.IsStorable(item.Name))
        {
            issues.Add(new SnapshotIssue(displayPath, "skipped, the name is not valid Unicode"));
            return null;
        }

        if (depth >= RepositorySession.MaximumDepth)
        {
            issues.Add(new SnapshotIssue(displayPath, $"skipped, it is nested deeper than {RepositorySession.MaximumDepth} folders"));
            return null;
        }

        try
        {
            if (item.LinkTarget is { } target)
            {
                return StoreLink(item, target);
            }

            return item is DirectoryInfo directory
                ? StoreDirectory(directory, item.Name, displayPath, relativePath, previous, depth + 1)
                : StoreFile((FileInfo)item, displayPath, previous);
        }
        catch (Exception exception) when (IsSourceProblem(exception))
        {
            issues.Add(new SnapshotIssue(displayPath, $"skipped, {exception.Message}"));
            return null;
        }
    }

    private TreeEntry StoreLink(FileSystemInfo item, string target)
    {
        links++;
        return new TreeEntry
        {
            Name = item.Name,
            Kind = EntryKind.Link,
            Modified = item.LastWriteTimeUtc,
            Target = target,
            TargetIsDirectory = item.Attributes.HasFlag(FileAttributes.Directory),
        };
    }

    private TreeEntry StoreFile(FileInfo file, string displayPath, TreeEntry? previous)
    {
        file.Refresh();
        var entry = new TreeEntry
        {
            Name = file.Name,
            Kind = EntryKind.File,
            Modified = file.LastWriteTimeUtc,
            Size = file.Length,
            ReadOnly = file.Attributes.HasFlag(FileAttributes.ReadOnly),
            Hidden = file.Attributes.HasFlag(FileAttributes.Hidden),
        };
        if (IsUnchanged(entry, previous))
        {
            unchangedFiles++;
            entry = entry with { Chunks = previous!.Chunks };
        }
        else
        {
            entry = StoreContent(file, displayPath, entry);
        }

        files++;
        bytes += entry.Size;
        progress?.Report(new BackupProgress(files, bytes, displayPath));
        return entry;
    }

    private TreeEntry StoreContent(FileInfo file, string displayPath, TreeEntry entry)
    {
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        var chunks = new List<Id256>();
        long size = 0;
        chunker.Begin(stream);
        while (chunker.TryReadNext(out var chunk))
        {
            cancellation.ThrowIfCancellationRequested();
            chunks.Add(writer.Add(BlobKind.Data, chunk.Span));
            size += chunk.Length;
            progress?.Report(new BackupProgress(files, bytes + size, displayPath));
        }

        if (size != entry.Size || File.GetLastWriteTimeUtc(stream.SafeFileHandle) != entry.Modified)
        {
            issues.Add(new SnapshotIssue(displayPath, "changed while it was being read, the stored copy may mix old and new content"));
        }

        return entry with { Size = size, Chunks = chunks.Count > 0 ? chunks : null };
    }

    private bool IsUnchanged(TreeEntry current, TreeEntry? previous) =>
        previous is { Kind: EntryKind.File }
        && previous.Size == current.Size
        && previous.Modified == current.Modified
        && (previous.Chunks ?? []).All(session.Index.Contains);

    private Id256 StoreTree(List<TreeEntry> entries)
    {
        entries.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
        return writer.Add(BlobKind.Tree, DocumentCodec.Encode(new TreeDocument(entries)));
    }

    private Dictionary<string, TreeEntry> PreviousEntries(Id256? tree)
    {
        if (tree is null)
        {
            return [];
        }

        try
        {
            return session.Blobs.ReadTree(tree.Value).Entries.ToDictionary(entry => entry.Name, StringComparer.Ordinal);
        }
        catch (DamagedObjectException)
        {
            return [];
        }
    }

    private FileSystemInfo[] ListItems(DirectoryInfo directory, string displayPath)
    {
        try
        {
            return directory.GetFileSystemInfos("*", EveryEntry);
        }
        catch (Exception exception) when (IsSourceProblem(exception))
        {
            issues.Add(new SnapshotIssue(displayPath, $"the folder could not be listed, {exception.Message}"));
            return [];
        }
    }

    private bool IsExcluded(FileSystemInfo item, string relativePath) =>
        excludes.Matches(item.Name, relativePath)
        || item.FullName.Equals(session.Repository.Location, FolderRules.Comparison);

    private static bool IsSourceProblem(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException;
}
