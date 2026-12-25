using Shardwell.Core.Chunking;
using Shardwell.Core.Cryptography;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class ChunkerTests
{
    private static readonly ChunkerSettings Settings = new(512, 2048, 8192);
    private static readonly DataKeys Keys = new(Sample.Bytes(1, DataKeys.KeySize));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(8192)]
    [InlineData(8193)]
    [InlineData(1_000_000)]
    public void Chunks_join_back_to_the_input(int length)
    {
        var content = Sample.Bytes(length, length);
        var chunks = Split(content, Keys);
        Assert.Equal(content, chunks.SelectMany(chunk => chunk).ToArray());
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, Settings.Maximum));
        Assert.All(chunks.SkipLast(1), chunk => Assert.True(chunk.Length > Settings.Minimum));
    }

    [Fact]
    public void Boundaries_do_not_depend_on_read_sizes()
    {
        var content = Sample.Bytes(2, 300_000);
        var whole = Split(content, Keys).Select(chunk => chunk.Length);
        var dribbled = Split(new DribblingStream(content), Keys).Select(chunk => chunk.Length);
        Assert.Equal(whole, dribbled);
    }

    [Fact]
    public void An_inserted_byte_changes_only_nearby_chunks()
    {
        var content = Sample.Bytes(3, 2_000_000);
        byte[] shifted = [.. content[..700_000], 42, .. content[700_000..]];
        var before = Split(content, Keys).Select(Convert.ToHexString).ToHashSet();
        var after = Split(shifted, Keys).Select(Convert.ToHexString).ToList();
        Assert.InRange(after.Count(chunk => !before.Contains(chunk)), 1, 6);
    }

    [Fact]
    public void Average_size_is_close_to_the_target()
    {
        var chunks = Split(Sample.Bytes(4, 8_000_000), Keys);
        Assert.InRange(chunks.Average(chunk => chunk.Length), Settings.Average * 0.7, Settings.Average * 1.6);
    }

    [Fact]
    public void Another_key_gives_other_boundaries()
    {
        using var otherKeys = new DataKeys(Sample.Bytes(5, DataKeys.KeySize));
        var content = Sample.Bytes(6, 200_000);
        Assert.NotEqual(Split(content, Keys).Select(chunk => chunk.Length), Split(content, otherKeys).Select(chunk => chunk.Length));
    }

    [Fact]
    public void Constant_input_is_cut_at_a_bounded_size()
    {
        var chunks = Split(new byte[100_000], Keys);
        Assert.Equal(100_000, chunks.Sum(chunk => chunk.Length));
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, Settings.Maximum));
    }

    [Fact]
    public void One_chunker_can_read_several_streams()
    {
        var chunker = new ContentChunker(Keys.GearTable, Settings);
        Assert.Equal(100_000, Drain(chunker, new MemoryStream(Sample.Bytes(7, 100_000))).Sum(chunk => chunk.Length));
        Assert.Equal(Sample.Bytes(8, 700), Drain(chunker, new MemoryStream(Sample.Bytes(8, 700))).SelectMany(chunk => chunk));
    }

    private static List<byte[]> Split(byte[] content, DataKeys keys) => Split(new MemoryStream(content), keys);

    private static List<byte[]> Split(Stream content, DataKeys keys) => Drain(new ContentChunker(keys.GearTable, Settings), content);

    private static List<byte[]> Drain(ContentChunker chunker, Stream content)
    {
        var chunks = new List<byte[]>();
        chunker.Begin(content);
        while (chunker.TryReadNext(out var chunk))
        {
            chunks.Add(chunk.ToArray());
        }

        return chunks;
    }

    private sealed class DribblingStream(byte[] content) : MemoryStream(content)
    {
        private int turn;

        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(count, 1 + (turn++ * 37 % 911)));
    }
}
