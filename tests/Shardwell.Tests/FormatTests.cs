using System.Text;
using Shardwell.Core;
using Shardwell.Core.Format;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class FormatTests : IDisposable
{
    private readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public void A_reader_written_from_the_format_document_recovers_a_file()
    {
        var content = Sample.Prose(1, 5000);
        folder.Write("letter.txt", content);
        using (var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks))
        {
            Sample.BackUp(repository, folder);
        }

        Assert.Equal(content, IndependentReader.ReadOnlyFile(folder.Repository, Sample.Password));
    }

    [Fact]
    public void Iterations_below_the_floor_are_not_accepted()
    {
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        var weakened = (repository.Config with { Iterations = 1000 }).WithChecksum();
        File.WriteAllBytes(folder.At("repository", "config.json"), weakened.Encode());
        Assert.Throws<DamagedObjectException>(() => Repository.Open(folder.Repository, Sample.Password));
    }

    [Fact]
    public void Edited_settings_break_the_key_even_with_a_fresh_checksum()
    {
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        var edited = (repository.Config with { PackTarget = 65536 }).WithChecksum();
        File.WriteAllBytes(folder.At("repository", "config.json"), edited.Encode());
        Assert.Throws<WrongPasswordException>(() => Repository.Open(folder.Repository, Sample.Password));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[1,2")]
    [InlineData("{\"format\":\"shardwell-repository\",\"version\":\"one\"}")]
    public void Malformed_configurations_are_rejected(string text) =>
        Assert.Throws<DamagedObjectException>(() => RepositoryConfig.Decode(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Malformed_index_content_never_crashes_the_decoder()
    {
        var pack = new PackRecord(Id256.CreateRandom(), [new PackEntry(BlobKind.Data, Id256.CreateRandom(), 100, 200)]);
        var valid = new IndexDocument([Id256.CreateRandom()], [pack]).Encode();
        Assert.Equal(pack.Entries, IndexDocument.Decode(valid, "index").Packs[0].Entries);
        for (var length = 0; length < valid.Length; length++)
        {
            Assert.Throws<DamagedObjectException>(() => IndexDocument.Decode(valid.AsSpan(0, length), "index"));
        }

        var random = new Random(1);
        for (var attempt = 0; attempt < 20_000; attempt++)
        {
            var mutated = (byte[])valid.Clone();
            mutated[random.Next(mutated.Length)] = (byte)random.Next(256);
            var failure = Record.Exception(() => IndexDocument.Decode(mutated, "index"));
            Assert.True(failure is null or DamagedObjectException, failure?.ToString());
        }
    }

    [Theory]
    [InlineData("{\"entries\":null}")]
    [InlineData("{}")]
    [InlineData("{\"entries\":[null]}")]
    [InlineData("{\"entries\":[{\"name\":\"a\",\"kind\":\"File\",\"size\":5}]}")]
    [InlineData("{\"entries\":[{\"name\":\"a\",\"kind\":\"Directory\"}]}")]
    [InlineData("{\"entries\":[{\"name\":\"a\",\"kind\":\"Link\"}]}")]
    [InlineData("{\"entries\":[{\"name\":\"a\",\"kind\":77}]}")]
    [InlineData("{\"entries\":[{\"name\":\"a\",\"kind\":\"File\"},{\"name\":\"a\",\"kind\":\"File\"}]}")]
    [InlineData("{\"entries\":[{\"name\":\"b\",\"kind\":\"File\"},{\"name\":\"a\",\"kind\":\"File\"}]}")]
    [InlineData("{\"entries\":[],\"extra\":1}")]
    public void Malformed_folder_listings_are_rejected(string text) =>
        Assert.Throws<DamagedObjectException>(() => DocumentCodec.DecodeTree(Encoding.UTF8.GetBytes(text), "tree"));

    [Fact]
    public void Content_that_expands_beyond_its_recorded_length_is_rejected()
    {
        var encoded = ContentEncoding.Encode(new byte[1_000_000]);
        Assert.True(encoded.Length < 1000);
        Assert.Throws<DamagedObjectException>(() => ContentEncoding.Decode(encoded, 1000, "blob"));
        Assert.Throws<DamagedObjectException>(() => ContentEncoding.Decode(encoded, 2_000_000, "blob"));
        Assert.Throws<DamagedObjectException>(() => ContentEncoding.Decode([], 0, "blob"));
        Assert.Throws<DamagedObjectException>(() => ContentEncoding.Decode([9, 1], 1, "blob"));
    }

    [Fact]
    public void Repeated_snapshots_never_repeat_ciphertext()
    {
        folder.Write("a.bin", Sample.Bytes(1, 3000));
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        var snapshots = Enumerable.Range(0, 20).Select(_ => Sample.BackUp(repository, folder).Id).ToList();
        var blocks = snapshots.Select(id => Convert.ToHexString(File.ReadAllBytes(folder.At("repository", "snapshots", id.ToString())).AsSpan(8, 16)));
        Assert.Equal(20, blocks.Distinct().Count());
    }
}
