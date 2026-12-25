using Shardwell.Core;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class DeduplicationTests : IDisposable
{
    private readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void Copies_cost_almost_nothing()
    {
        var content = Sample.Bytes(1, 5 * 1024 * 1024);
        folder.Write("original.bin", content);
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.RealChunks);
        var first = Sample.BackUp(repository, folder);
        folder.Write(Path.Combine("elsewhere", "copy.bin"), content);
        var second = Sample.BackUp(repository, folder);
        Assert.True(first.Document.Totals.AddedBytes >= content.Length);
        Assert.True(second.Document.Totals.AddedBytes < 4096);
    }

    [Fact]
    public void An_insertion_near_the_start_stores_only_a_few_chunks()
    {
        var content = Sample.Bytes(2, 32 * 1024 * 1024);
        folder.Write("image.bin", content);
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.RealChunks);
        Sample.BackUp(repository, folder);
        folder.Write("image.bin", [.. content[..1000], .. Sample.Bytes(3, 77), .. content[1000..]]);
        var second = Sample.BackUp(repository, folder);
        Assert.InRange(second.Document.Totals.AddedBytes, 1, 9 * 1024 * 1024);
    }

    [Fact]
    public void Text_is_compressed()
    {
        folder.Write("prose.txt", Sample.Prose(4, 8 * 1024 * 1024));
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.RealChunks);
        Assert.True(Sample.BackUp(repository, folder).Document.Totals.AddedBytes < 4 * 1024 * 1024);
    }
}
