using System.Text;
using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class RepositoryTests : IDisposable
{
    private readonly TestFolder folder = new();

    public void Dispose() => folder.Dispose();

    [Theory]
    [InlineData("wrong password")]
    [InlineData("a long test passphrase ")]
    [InlineData("A long test passphrase")]
    [InlineData("")]
    public void A_wrong_password_does_not_open(string password)
    {
        Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks).Dispose();
        Assert.Throws<WrongPasswordException>(() => Repository.Open(folder.Repository, password));
    }

    [Fact]
    public void Equivalent_unicode_spellings_of_a_password_open()
    {
        Repository.Create(folder.Repository, "caf\u00e9 at midnight", Sample.SmallChunks).Dispose();
        Repository.Open(folder.Repository, "cafe\u0301 at midnight").Dispose();
    }

    [Fact]
    public void Changing_the_password_keeps_the_snapshots()
    {
        folder.Write("a.txt", [1, 2, 3]);
        using (var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks))
        {
            Sample.BackUp(repository, folder);
            Assert.Throws<WrongPasswordException>(() => repository.ChangePassword("not the password", "another password"));
            Assert.Throws<ShardwellException>(() => repository.ChangePassword(Sample.Password, "short"));
            repository.ChangePassword(Sample.Password, "another password");
        }

        Assert.Throws<WrongPasswordException>(() => Repository.Open(folder.Repository, Sample.Password));
        using var reopened = Repository.Open(folder.Repository, "another password");
        Assert.True(Verify.Run(reopened, readAllData: true).IsHealthy);
    }

    [Fact]
    public void Creation_needs_an_empty_folder_and_a_usable_password()
    {
        Assert.Throws<ShardwellException>(() => Repository.Create(folder.Repository, "short", Sample.SmallChunks));
        folder.Write("a.txt", [1]);
        Assert.Throws<ShardwellException>(() => Repository.Create(folder.Source, Sample.Password, Sample.SmallChunks));
        Assert.Throws<ShardwellException>(() => Repository.Open(folder.Source, Sample.Password));
        Assert.Throws<ShardwellException>(() => Repository.Open(folder.At("missing"), Sample.Password));
    }

    [Fact]
    public void Nothing_readable_reaches_the_repository()
    {
        const string marker = "extremely-recognisable-marker";
        folder.Write($"{marker}.txt", Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(marker, 40))));
        using (var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks))
        {
            Backup.Run(repository, new BackupRequest { Sources = [folder.Source], Tags = [marker], Host = marker });
        }

        foreach (var file in Directory.EnumerateFiles(folder.Repository, "*", SearchOption.AllDirectories))
        {
            Assert.Equal(-1, File.ReadAllBytes(file).AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)));
            Assert.DoesNotContain(marker, file, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Equal_repositories_share_no_ciphertext()
    {
        folder.Write("same.bin", Sample.Bytes(1, 20_000));
        var contents = new List<HashSet<string>>();
        foreach (var name in new[] { "first", "second" })
        {
            using var repository = Repository.Create(folder.At(name), Sample.Password, Sample.SmallChunks);
            Sample.BackUp(repository, folder);
            contents.Add(Directory.EnumerateFiles(folder.At(name, "packs"), "*", SearchOption.AllDirectories)
                .SelectMany(file => File.ReadAllBytes(file).Skip(8).Chunk(16).Where(block => block.Length == 16).Select(Convert.ToHexString))
                .ToHashSet());
        }

        Assert.Empty(contents[0].Intersect(contents[1]));
    }

    [Fact]
    public void Writers_exclude_everyone_and_readers_share()
    {
        folder.Write("a.txt", [1]);
        using var first = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        using var second = Repository.Open(folder.Repository, Sample.Password);
        using (first.OpenForWriting())
        {
            Assert.Throws<RepositoryLockedException>(() => Sample.BackUp(second, folder));
            Assert.Throws<RepositoryLockedException>(() => second.OpenForReading());
            Assert.Throws<RepositoryLockedException>(() => Prune.Run(second));
            Assert.Throws<RepositoryLockedException>(() => second.ChangePassword(Sample.Password, "another password"));
        }

        using (first.OpenForReading())
        using (second.OpenForReading())
        {
            Assert.Throws<RepositoryLockedException>(() => Sample.BackUp(second, folder));
        }

        Assert.Equal(1, Sample.BackUp(second, folder).Document.Totals.Files);
    }

    [Fact]
    public void Snapshots_are_found_by_prefix()
    {
        folder.Write("a.txt", [1]);
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        using (var empty = repository.OpenForReading())
        {
            Assert.Throws<ShardwellException>(() => empty.FindSnapshot("latest"));
        }

        Sample.BackUp(repository, folder);
        var latest = Sample.BackUp(repository, folder);
        using var session = repository.OpenForReading();
        Assert.Equal(latest.Id, session.FindSnapshot("latest").Id);
        Assert.Equal(latest.Id, session.FindSnapshot(latest.Id.ToString()[..10].ToUpperInvariant()).Id);
        Assert.Throws<ShardwellException>(() => session.FindSnapshot("abc"));
        Assert.Throws<ShardwellException>(() => session.FindSnapshot("zzzzzz"));
    }
}
