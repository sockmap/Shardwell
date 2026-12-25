using System.Security.Cryptography;
using Shardwell.Core.Chunking;
using Shardwell.Core.Cryptography;
using Shardwell.Core.Format;
using Shardwell.Core.Storage;

namespace Shardwell.Core;

public sealed record RepositoryOptions
{
    public ChunkerSettings Chunker { get; init; } = ChunkerSettings.Default;

    public int PackTarget { get; init; } = 16 * 1024 * 1024;

    public int Iterations { get; init; } = PasswordKey.DefaultIterations;
}

public sealed class Repository : IDisposable
{
    private Repository(ObjectStore store, DataKeys keys, RepositoryConfig config)
    {
        Store = store;
        Keys = keys;
        Config = config;
    }

    public RepositoryConfig Config { get; private set; }

    public string Location => Store.Root;

    internal ObjectStore Store { get; }

    internal DataKeys Keys { get; }

    public static Repository Create(string path, string password, RepositoryOptions? options = null, IStoreObserver? observer = null)
    {
        PasswordKey.RequireAcceptable(password);
        options ??= new RepositoryOptions();
        if (!options.Chunker.IsValid)
        {
            throw new ShardwellException("The chunk sizes are not valid.");
        }

        var store = new ObjectStore(path, observer);
        store.CreateLayout();
        var keys = DataKeys.CreateRandom();
        var config = Protect(NewConfig(options), keys, password);
        store.WriteConfig(config.Encode());
        return new Repository(store, keys, config);
    }

    public static Repository Open(string path, string password, IStoreObserver? observer = null)
    {
        var store = new ObjectStore(path, observer);
        var config = RepositoryConfig.Decode(store.ReadConfig());
        return new Repository(store, Unlock(config, password), config);
    }

    public void ChangePassword(string currentPassword, string newPassword)
    {
        PasswordKey.RequireAcceptable(newPassword);
        using var exclusive = Store.AcquireExclusive();
        var current = RepositoryConfig.Decode(Store.ReadConfig());
        Unlock(current, currentPassword).Dispose();
        var updated = Protect(current, Keys, newPassword);
        Store.WriteConfig(updated.Encode());
        Config = updated;
    }

    public RepositorySession OpenForReading() => new(this, Store.AcquireShared());

    internal RepositorySession OpenForWriting() => new(this, Store.AcquireExclusive());

    public void Dispose() => Keys.Dispose();

    private static RepositoryConfig NewConfig(RepositoryOptions options) => new()
    {
        Format = RepositoryConfig.FormatName,
        Version = RepositoryConfig.CurrentVersion,
        RepositoryId = Guid.NewGuid().ToString("N"),
        Created = DateTime.UtcNow,
        Chunker = options.Chunker,
        PackTarget = options.PackTarget,
        KeyDerivation = PasswordKey.Algorithm,
        Iterations = options.Iterations,
        Salt = "",
        WrappedKey = "",
        Checksum = "",
    };

    private static RepositoryConfig Protect(RepositoryConfig config, DataKeys keys, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(PasswordKey.SaltSize);
        var salted = config with { Salt = Convert.ToHexString(salt).ToLowerInvariant() };
        var dataKey = new byte[DataKeys.KeySize];
        keys.CopyKeyTo(dataKey);
        try
        {
            var wrapped = PasswordKey.Wrap(password, salt, salted.Iterations, dataKey, salted.KeyAssociatedData());
            return (salted with { WrappedKey = Convert.ToHexString(wrapped).ToLowerInvariant() }).WithChecksum();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }

    private static DataKeys Unlock(RepositoryConfig config, string password)
    {
        var dataKey = PasswordKey.Unwrap(
            password,
            Convert.FromHexString(config.Salt),
            config.Iterations,
            Convert.FromHexString(config.WrappedKey),
            config.KeyAssociatedData());
        try
        {
            return new DataKeys(dataKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dataKey);
        }
    }
}
