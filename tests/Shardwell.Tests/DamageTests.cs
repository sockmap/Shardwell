using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class DamageTests : IDisposable
{
    private readonly TestFolder folder = new();
    private readonly Repository repository;

    public DamageTests()
    {
        folder.Write("a.bin", Sample.Bytes(1, 300));
        folder.Write("b.txt", Sample.Prose(2, 900));
        repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        Sample.BackUp(repository, folder);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    public void Dispose()
    {
        repository.Dispose();
        folder.Dispose();
    }

    [Theory]
    [InlineData("config.json")]
    [InlineData("packs")]
    [InlineData("indexes")]
    [InlineData("snapshots")]
    public void Shortened_extended_and_emptied_files_are_detected(string location)
    {
        foreach (var file in FilesIn(location))
        {
            var original = File.ReadAllBytes(file);
            foreach (var damaged in new[] { [], original[..^1], original[..(original.Length / 2)], [.. original, 0], new byte[original.Length] })
            {
                File.WriteAllBytes(file, damaged);
                Assert.False(Verify.Run(repository, readAllData: true).IsHealthy);
            }

            File.WriteAllBytes(file, original);
        }
    }

    [Fact]
    public void Missing_packs_and_indexes_are_detected()
    {
        foreach (var file in FilesIn("packs").Concat(FilesIn("indexes")))
        {
            var original = File.ReadAllBytes(file);
            File.Delete(file);
            var report = Verify.Run(repository, readAllData: false);
            Assert.False(report.IsHealthy);
            Assert.NotEmpty(report.AffectedPaths);
            File.WriteAllBytes(file, original);
        }
    }

    [Theory]
    [InlineData("packs")]
    [InlineData("snapshots")]
    public void An_object_stored_under_another_name_is_rejected(string location)
    {
        var file = FilesIn(location)[0];
        var name = Path.GetFileName(file);
        var renamed = Path.Combine(Path.GetDirectoryName(file)!, name[..^1] + (name[^1] == '0' ? '1' : '0'));
        File.Move(file, renamed);
        Assert.False(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    [Fact]
    public void A_damaged_chunk_names_the_affected_file_and_the_rest_still_restores()
    {
        folder.Write("large.bin", Sample.Bytes(5, 200_000));
        var snapshot = Sample.BackUp(repository, folder);
        var largest = FilesIn("packs").MaxBy(file => new FileInfo(file).Length)!;
        FlipByte(largest, 5000);
        var report = Verify.Run(repository, readAllData: true);
        Assert.Equal("source/large.bin", Assert.Single(report.AffectedPaths).Path);
        Assert.True(Verify.Run(repository, readAllData: false).IsHealthy);
        var result = Sample.RestoreAll(repository, snapshot, folder.Destination);
        Assert.Equal("source/large.bin", Assert.Single(result.Issues).Path);
        Assert.Equal(2, result.Files);
        Assert.Equal(["a.bin", "b.txt"], Directory.EnumerateFiles(folder.At("restored", "source")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void A_new_backup_heals_a_missing_pack()
    {
        foreach (var pack in FilesIn("packs"))
        {
            File.Delete(pack);
        }

        Assert.NotEmpty(Verify.Run(repository, readAllData: true).AffectedPaths);
        Sample.BackUp(repository, folder);
        Assert.Empty(Verify.Run(repository, readAllData: true).AffectedPaths);
        Prune.Run(repository);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    [Fact]
    public void A_damaged_index_is_rebuilt_from_the_packs()
    {
        FlipByte(FilesIn("indexes")[0], 40);
        Assert.Throws<DamagedObjectException>(() => Prune.Run(repository));
        Assert.False(Verify.Run(repository, readAllData: true).IsHealthy);
        Prune.RebuildIndex(repository);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    [Fact]
    public void Prune_refuses_to_run_when_a_snapshot_or_its_data_is_damaged()
    {
        folder.Write("more.bin", Sample.Bytes(8, 5000));
        Sample.BackUp(repository, folder);
        var snapshot = FilesIn("snapshots")[0];
        var original = File.ReadAllBytes(snapshot);
        FlipByte(snapshot, 30);
        var before = FilesIn("packs");
        Assert.Throws<DamagedObjectException>(() => Prune.Run(repository, wasteLimit: 0));
        File.WriteAllBytes(snapshot, original);
        var pack = before.MaxBy(file => new FileInfo(file).Length)!;
        var packContent = File.ReadAllBytes(pack);
        File.Delete(pack);
        Assert.Throws<ShardwellException>(() => Prune.Run(repository, wasteLimit: 0));
        File.WriteAllBytes(pack, packContent);
        Assert.Equal(before, FilesIn("packs"));
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    private List<string> FilesIn(string location)
    {
        var path = Path.Combine(folder.Repository, location);
        return File.Exists(path) ? [path] : [.. Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
    }

    private static void FlipByte(string file, int position)
    {
        var content = File.ReadAllBytes(file);
        content[position] ^= 0x10;
        File.WriteAllBytes(file, content);
    }
}
