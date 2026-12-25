using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Core.Format;
using Shardwell.Core.Storage;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class RestoreSafetyTests : IDisposable
{
    private readonly TestFolder folder = new();
    private readonly Repository repository;

    public RestoreSafetyTests() => repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);

    public void Dispose()
    {
        repository.Dispose();
        folder.Dispose();
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../escape.txt")]
    [InlineData("a/b")]
    [InlineData("")]
    public void A_forged_snapshot_with_an_unstorable_name_is_rejected(string name)
    {
        var snapshot = Forge(FileEntry(name));
        Assert.Throws<DamagedObjectException>(() => Sample.RestoreAll(repository, snapshot, folder.Destination));
        AssertNothingEscaped();
    }

    [Theory]
    [InlineData("..\\escape.txt")]
    [InlineData("C:\\escape.txt")]
    [InlineData("C:escape.txt")]
    [InlineData("good.txt:hidden")]
    [InlineData("NUL")]
    [InlineData("dots...")]
    public void A_forged_snapshot_with_a_dangerous_windows_name_is_skipped(string name)
    {
        var snapshot = Forge(FileEntry(name));
        var result = Sample.RestoreAll(repository, snapshot, folder.Destination);
        Assert.Contains("not safe", Assert.Single(result.Issues).Reason, StringComparison.Ordinal);
        Assert.Equal(0, result.Files);
        AssertNothingEscaped();
    }

    [Theory]
    [InlineData("..\\outside")]
    [InlineData("C:\\Windows")]
    [InlineData("\\\\server\\share")]
    [InlineData("inner\\..\\..\\outside")]
    public void Links_leading_outside_are_not_created(string target)
    {
        var snapshot = Forge(LinkEntry("link", target));
        var result = Sample.RestoreAll(repository, snapshot, folder.Destination);
        Assert.Contains("outside the restore folder", Assert.Single(result.Issues).Reason, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Destination));
    }

    [Fact]
    public void A_safe_link_is_created_or_the_missing_privilege_is_reported()
    {
        var snapshot = Forge(FileEntry("file.txt"), LinkEntry("link", "file.txt"));
        var result = Sample.RestoreAll(repository, snapshot, folder.Destination);
        var link = new FileInfo(folder.At("restored", "link"));
        Assert.Equal(1, result.Files);
        Assert.Equal(1, result.Links + result.Issues.Count);
        Assert.Equal(result.Links == 1 ? "file.txt" : null, link.LinkTarget);
    }

    [Fact]
    public void An_existing_junction_in_the_destination_is_not_followed()
    {
        folder.Write(Path.Combine("inner", "file.txt"), [1, 2, 3]);
        Sample.BackUp(repository, folder);
        Directory.CreateDirectory(folder.At("outside"));
        Directory.CreateDirectory(folder.At("restored", "source"));
        Junction.Create(folder.At("restored", "source", "inner"), folder.At("outside"));
        foreach (var overwrite in new[] { false, true })
        {
            var result = Restore.Run(repository, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination, Overwrite = overwrite });
            Assert.Equal("source/inner", Assert.Single(result.Issues).Path);
            Assert.Empty(Directory.EnumerateFileSystemEntries(folder.At("outside")));
        }
    }

    [Fact]
    public void Existing_files_are_kept_unless_overwriting_is_requested()
    {
        folder.Write("kept.txt", [1, 2, 3]);
        folder.Write("new.txt", [4]);
        var snapshot = Sample.BackUp(repository, folder);
        Directory.CreateDirectory(folder.At("restored", "source"));
        var existing = folder.At("restored", "source", "kept.txt");
        File.WriteAllText(existing, "mine");
        var careful = Sample.RestoreAll(repository, snapshot, folder.Destination);
        Assert.Equal(["source/kept.txt"], careful.KeptExisting);
        Assert.Equal(1, careful.Files);
        Assert.Equal("mine", File.ReadAllText(existing));
        var replacing = Restore.Run(repository, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination, Overwrite = true });
        Assert.True(replacing.IsComplete);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(existing));
    }

    [Fact]
    public void Files_and_folders_never_replace_each_other()
    {
        folder.Write("name", [1]);
        folder.Write(Path.Combine("folder", "x.txt"), [2]);
        Sample.BackUp(repository, folder);
        Directory.CreateDirectory(folder.At("restored", "source", "name"));
        File.WriteAllText(folder.At("restored", "source", "folder"), "a file");
        var result = Restore.Run(repository, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination, Overwrite = true });
        Assert.Equal(["source/folder", "source/name"], result.Issues.Select(issue => issue.Path));
        Assert.Equal("a file", File.ReadAllText(folder.At("restored", "source", "folder")));
    }

    [Fact]
    public void Names_that_differ_only_in_case_do_not_overwrite_each_other()
    {
        Forge(FileEntry("Readme.txt"), FileEntry("readme.txt"));
        var result = Restore.Run(repository, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination, Overwrite = true });
        Assert.Equal(1, result.Files);
        Assert.Equal("readme.txt", Assert.Single(result.Issues).Path);
    }

    [Fact]
    public void Single_paths_restore_without_the_rest()
    {
        folder.Write("a.txt", [1]);
        folder.Write(Path.Combine("deep", "b.txt"), [2]);
        folder.Write(Path.Combine("deep", "er", "c.txt"), [3]);
        folder.Write(Path.Combine("other", "d.txt"), [4]);
        Sample.BackUp(repository, folder);
        var request = new RestoreRequest { Snapshot = "latest", Destination = folder.Destination, Paths = ["source/deep/er", "source\\a.txt"] };
        Assert.True(Restore.Run(repository, request).IsComplete);
        var restored = Directory.EnumerateFiles(folder.Destination, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(folder.Destination, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);
        Assert.Equal(["source/a.txt", "source/deep/er/c.txt"], restored);
        Assert.Throws<ShardwellException>(() => Restore.Run(repository, request with { Paths = ["source/none.txt"] }));
        Assert.Throws<ShardwellException>(() => Restore.Run(repository, request with { Paths = ["../source"] }));
    }

    [Fact]
    public void Restoring_into_the_repository_is_refused()
    {
        folder.Write("a.txt", [1]);
        var snapshot = Sample.BackUp(repository, folder);
        Assert.Throws<ShardwellException>(() => Sample.RestoreAll(repository, snapshot, folder.Repository));
        Assert.Throws<ShardwellException>(() => Sample.RestoreAll(repository, snapshot, folder.At("repository", "packs", "x")));
        Assert.Throws<ShardwellException>(() => Sample.RestoreAll(repository, snapshot, " "));
    }

    [Fact]
    public void A_cancelled_restore_leaves_no_partial_files()
    {
        folder.Write("a.bin", Sample.Bytes(1, 400_000));
        Sample.BackUp(repository, folder);
        using var cancellation = new CancellationTokenSource();
        var progress = new CancelAfter(cancellation, 100_000);
        Assert.Throws<OperationCanceledException>(() =>
            Restore.Run(repository, new RestoreRequest { Snapshot = "latest", Destination = folder.Destination }, progress, cancellation.Token));
        Assert.Empty(Directory.EnumerateFiles(folder.Destination, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void A_wrong_recorded_size_is_not_restored()
    {
        var snapshot = Forge(FileEntry("file.txt") with { Size = 99 });
        Assert.Single(Sample.RestoreAll(repository, snapshot, folder.Destination).Issues);
        Assert.Empty(Directory.EnumerateFiles(folder.Destination));
        Assert.False(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    private Snapshot Forge(params TreeEntry[] entries)
    {
        using var session = repository.OpenForWriting();
        using var writer = new BlobWriter(session.Store, repository.Keys, session.Index, repository.Config.PackTarget);
        writer.Add(BlobKind.Data, [1, 2, 3]);
        var tree = writer.Add(BlobKind.Tree, DocumentCodec.Encode(new TreeDocument(entries)));
        writer.Complete();
        var document = new SnapshotDocument
        {
            Created = DateTime.UtcNow,
            Host = "forged",
            Sources = [new SnapshotSource("forged", folder.Source)],
            Tags = [],
            Tree = tree,
            Totals = new SnapshotTotals(0, 0, 0, 0, 0, 0),
            Issues = [],
        };
        return new Snapshot(SealedObjects.Write(session.Store, repository.Keys, ObjectKind.Snapshot, DocumentCodec.Encode(document)), document);
    }

    private TreeEntry FileEntry(string name) => new()
    {
        Name = name,
        Kind = EntryKind.File,
        Size = 3,
        Modified = DateTime.UtcNow,
        Chunks = [repository.Keys.Identify(BlobKind.Data, [1, 2, 3])],
    };

    private static TreeEntry LinkEntry(string name, string target) => new()
    {
        Name = name,
        Kind = EntryKind.Link,
        Modified = DateTime.UtcNow,
        Target = target,
    };

    private void AssertNothingEscaped()
    {
        Assert.Equal(["repository", "restored"], Directory.EnumerateFileSystemEntries(folder.Root).Select(Path.GetFileName).Order());
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.Destination));
    }

    private sealed class CancelAfter(CancellationTokenSource cancellation, long bytes) : IProgress<RestoreProgress>
    {
        public void Report(RestoreProgress value)
        {
            if (value.Bytes >= bytes)
            {
                cancellation.Cancel();
            }
        }
    }
}
