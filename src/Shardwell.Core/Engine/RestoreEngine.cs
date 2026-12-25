using Shardwell.Core.Format;
using Shardwell.Core.Paths;

namespace Shardwell.Core.Engine;

public sealed record RestoreRequest
{
    public required string Snapshot { get; init; }

    public required string Destination { get; init; }

    public IReadOnlyList<string> Paths { get; init; } = [];

    public bool Overwrite { get; init; }
}

public sealed record RestoreProgress(long Files, long Bytes, string Current);

public sealed record RestoreResult(
    long Files,
    long Bytes,
    long Directories,
    long Links,
    IReadOnlyList<string> KeptExisting,
    IReadOnlyList<SnapshotIssue> Issues)
{
    public bool IsComplete => KeptExisting.Count == 0 && Issues.Count == 0;
}

public static class Restore
{
    public static RestoreResult Run(Repository repository, RestoreRequest request, IProgress<RestoreProgress>? progress = null, CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(request.Destination))
        {
            throw new ShardwellException("Name a folder to restore into.");
        }

        var destination = FolderRules.Normalize(request.Destination);
        if (FolderRules.IsSameOrInside(destination, repository.Location))
        {
            throw new ShardwellException("The restore folder is inside the repository. Choose another folder.");
        }

        if (File.Exists(destination))
        {
            throw new ShardwellException($"'{destination}' is a file. Choose a folder to restore into.");
        }

        using var session = repository.OpenForReading();
        var snapshot = session.FindSnapshot(request.Snapshot);
        var selection = Selection.Create(session, snapshot, request.Paths);
        Directory.CreateDirectory(destination);
        var run = new RestoreRun(session, destination, request.Overwrite, progress, cancellation);
        return run.Execute(snapshot.Document.Tree, selection);
    }
}

internal sealed class Selection
{
    private readonly Dictionary<string, Selection> children = new(StringComparer.Ordinal);

    public bool IsEverything { get; private set; }

    public static Selection Create(RepositorySession session, Snapshot snapshot, IReadOnlyList<string> paths)
    {
        var root = new Selection { IsEverything = paths.Count == 0 };
        foreach (var path in paths)
        {
            var parts = SnapshotPath.Split(path);
            RequireExisting(session, snapshot, path, parts);
            root.Include(parts);
        }

        return root;
    }

    public Selection? For(string name) => IsEverything ? this : children.GetValueOrDefault(name);

    private static void RequireExisting(RepositorySession session, Snapshot snapshot, string path, string[] parts)
    {
        if (parts.Length > 0 && session.ListFolder(snapshot, string.Join('/', parts[..^1])).All(entry => entry.Name != parts[^1]))
        {
            throw new ShardwellException($"'{path}' is not in this snapshot.");
        }
    }

    private void Include(string[] parts)
    {
        var current = this;
        foreach (var part in parts)
        {
            if (!current.children.TryGetValue(part, out var next))
            {
                next = new Selection();
                current.children.Add(part, next);
            }

            current = next;
        }

        current.IsEverything = true;
    }
}

internal sealed class RestoreRun(
    RepositorySession session,
    string destination,
    bool overwrite,
    IProgress<RestoreProgress>? progress,
    CancellationToken cancellation)
{
    private readonly List<string> keptExisting = [];
    private readonly List<SnapshotIssue> issues = [];
    private readonly List<(string Path, TreeEntry Entry)> createdDirectories = [];
    private readonly List<(string Path, string DisplayPath, TreeEntry Entry, int Depth)> pendingLinks = [];
    private long files;
    private long bytes;
    private long links;

    public RestoreResult Execute(Id256 tree, Selection selection)
    {
        RestoreFolder(tree, destination, "", selection, 0);
        foreach (var (path, displayPath, entry, depth) in pendingLinks)
        {
            Attempt(displayPath, () => RestoreLink(path, displayPath, entry, depth));
        }

        for (var position = createdDirectories.Count - 1; position >= 0; position--)
        {
            var (path, entry) = createdDirectories[position];
            Attempt(Path.GetRelativePath(destination, path), () => ApplyMetadata(new DirectoryInfo(path), entry));
        }

        return new RestoreResult(files, bytes, createdDirectories.Count, links, keptExisting, issues);
    }

    private void RestoreFolder(Id256 tree, string folder, string displayPath, Selection selection, int depth)
    {
        if (depth > RepositorySession.MaximumDepth)
        {
            throw new ShardwellException("The snapshot is nested too deeply.");
        }

        var usedNames = new HashSet<string>(FolderRules.Comparer);
        foreach (var entry in session.Blobs.ReadTree(tree).Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            if (selection.For(entry.Name) is not { } selected)
            {
                continue;
            }

            var entryPath = SnapshotPath.Join(displayPath, entry.Name);
            if (!NameRules.IsRestorable(entry.Name))
            {
                issues.Add(new SnapshotIssue(entryPath, "skipped, this name is not safe on this system"));
            }
            else if (!usedNames.Add(entry.Name))
            {
                issues.Add(new SnapshotIssue(entryPath, "skipped, another entry has the same name in different letter case"));
            }
            else
            {
                Attempt(entryPath, () => RestoreEntry(entry, Path.Combine(folder, entry.Name), entryPath, selected, depth));
            }
        }
    }

    private void RestoreEntry(TreeEntry entry, string path, string displayPath, Selection selection, int depth)
    {
        switch (entry.Kind)
        {
            case EntryKind.Directory:
                CreateFolder(path, entry);
                RestoreFolder(entry.Tree!.Value, path, displayPath, selection, depth + 1);
                break;
            case EntryKind.File:
                RestoreFile(path, displayPath, entry);
                break;
            case EntryKind.Link:
                pendingLinks.Add((path, displayPath, entry, depth));
                break;
            default:
                throw new ShardwellException("The entry has an unknown type.");
        }
    }

    private void CreateFolder(string path, TreeEntry entry)
    {
        if (FolderRules.IsLink(path))
        {
            throw new ShardwellException("skipped, a link already exists at this place and would lead outside the restore folder");
        }

        if (File.Exists(path))
        {
            throw new ShardwellException("skipped, a file already exists where this folder belongs");
        }

        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path);
            createdDirectories.Add((path, entry));
        }
    }

    private void RestoreFile(string path, string displayPath, TreeEntry entry)
    {
        if (Directory.Exists(path))
        {
            throw new ShardwellException("skipped, a folder already exists where this file belongs");
        }

        if (!overwrite && Exists(path))
        {
            keptExisting.Add(displayPath);
            return;
        }

        var partial = Path.Combine(Path.GetDirectoryName(path)!, $".shardwell-{Guid.NewGuid():N}.partial");
        try
        {
            WriteContent(partial, entry, displayPath);
            File.SetLastWriteTimeUtc(partial, entry.Modified);
            File.Move(partial, path, overwrite);
        }
        finally
        {
            File.Delete(partial);
        }

        ApplyAttributes(new FileInfo(path), entry);
        files++;
        bytes += entry.Size;
        progress?.Report(new RestoreProgress(files, bytes, displayPath));
    }

    private void WriteContent(string partial, TreeEntry entry, string displayPath)
    {
        using var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1);
        foreach (var chunk in entry.Chunks ?? [])
        {
            cancellation.ThrowIfCancellationRequested();
            output.Write(session.Blobs.Read(BlobKind.Data, chunk));
            progress?.Report(new RestoreProgress(files, bytes + output.Position, displayPath));
        }

        if (output.Position != entry.Size)
        {
            throw new ShardwellException("skipped, the stored content does not have the recorded size");
        }
    }

    private void RestoreLink(string path, string displayPath, TreeEntry entry, int depth)
    {
        if (!LinkRules.StaysInside(entry.Target!, depth))
        {
            throw new ShardwellException($"skipped, the link points outside the restore folder ({entry.Target})");
        }

        if (Exists(path) || Directory.Exists(path))
        {
            keptExisting.Add(displayPath);
            return;
        }

        if (entry.TargetIsDirectory)
        {
            Directory.CreateSymbolicLink(path, entry.Target!);
        }
        else
        {
            File.CreateSymbolicLink(path, entry.Target!);
        }

        links++;
    }

    private void Attempt(string displayPath, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ShardwellException or ArgumentException)
        {
            issues.Add(new SnapshotIssue(displayPath, exception.Message));
        }
    }

    private static bool Exists(string path) => File.Exists(path) || FolderRules.IsLink(path);

    private static void ApplyMetadata(DirectoryInfo directory, TreeEntry entry)
    {
        directory.LastWriteTimeUtc = entry.Modified;
        ApplyAttributes(directory, entry);
    }

    private static void ApplyAttributes(FileSystemInfo item, TreeEntry entry)
    {
        var wanted = (entry.ReadOnly ? FileAttributes.ReadOnly : 0) | (entry.Hidden ? FileAttributes.Hidden : 0);
        if (wanted != 0)
        {
            item.Attributes |= wanted;
        }
    }
}
