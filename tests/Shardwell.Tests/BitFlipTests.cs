using Shardwell.Core;
using Shardwell.Core.Engine;
using Shardwell.Tests.Support;

namespace Shardwell.Tests;

public sealed class ConfigBitFlipTests() : BitFlipTests("config.json");

public sealed class DataPackBitFlipTests() : BitFlipTests("packs", largest: true);

public sealed class TreePackBitFlipTests() : BitFlipTests("packs", largest: false);

public sealed class IndexBitFlipTests() : BitFlipTests("indexes");

public sealed class SnapshotBitFlipTests() : BitFlipTests("snapshots");

public abstract class BitFlipTests(string location, bool? largest = null) : IDisposable
{
    private readonly TestFolder folder = new();

    public void Dispose()
    {
        folder.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Every_single_flipped_bit_is_detected()
    {
        folder.Write("a.bin", Sample.Bytes(1, 300));
        folder.Write("b.txt", Sample.Prose(2, 900));
        using var repository = Repository.Create(folder.Repository, Sample.Password, Sample.SmallChunks);
        Sample.BackUp(repository, folder);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
        var file = ChooseFile();
        var original = File.ReadAllBytes(file);
        Assert.True(original.Length > 100);
        for (var bit = 0; bit < original.Length * 8; bit++)
        {
            var damaged = (byte[])original.Clone();
            damaged[bit / 8] ^= (byte)(1 << (bit % 8));
            File.WriteAllBytes(file, damaged);
            Assert.False(Verify.Run(repository, readAllData: true).IsHealthy, $"bit {bit} of {location} went unnoticed");
        }

        File.WriteAllBytes(file, original);
        Assert.True(Verify.Run(repository, readAllData: true).IsHealthy);
    }

    private string ChooseFile()
    {
        var path = Path.Combine(folder.Repository, location);
        if (File.Exists(path))
        {
            return path;
        }

        var files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).OrderBy(file => new FileInfo(file).Length).ToList();
        Assert.Equal(largest is null ? 1 : 2, files.Count);
        return largest == false ? files[0] : files[^1];
    }
}
