using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shardwell.Core.Chunking;
using Shardwell.Core.Cryptography;

namespace Shardwell.Core.Format;

public sealed record RepositoryConfig
{
    public const string FormatName = "shardwell-repository";
    public const int CurrentVersion = 1;
    public const int MaximumFileSize = 64 * 1024;

    public required string Format { get; init; }

    public required int Version { get; init; }

    public required string RepositoryId { get; init; }

    public required DateTime Created { get; init; }

    public required ChunkerSettings Chunker { get; init; }

    public required int PackTarget { get; init; }

    public required string KeyDerivation { get; init; }

    public required int Iterations { get; init; }

    public required string Salt { get; init; }

    public required string WrappedKey { get; init; }

    public required string Checksum { get; init; }

    internal byte[] Encode() => JsonSerializer.SerializeToUtf8Bytes(this, ConfigJson.Default.RepositoryConfig);

    internal byte[] KeyAssociatedData() => (this with { WrappedKey = "", Checksum = "" }).Encode();

    internal RepositoryConfig WithChecksum() => this with { Checksum = ComputeChecksum() };

    internal static RepositoryConfig Decode(byte[] content)
    {
        RepositoryConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(content, ConfigJson.Default.RepositoryConfig);
        }
        catch (JsonException exception)
        {
            throw new DamagedObjectException("config.json", "it is not a valid repository configuration", exception);
        }

        if (config is null || !config.Encode().AsSpan().SequenceEqual(content) || config.Checksum != config.ComputeChecksum())
        {
            throw new DamagedObjectException("config.json", "the checksum does not match, the file was changed or damaged");
        }

        config.RequireSupported();
        return config;
    }

    private string ComputeChecksum() =>
        Convert.ToHexString(SHA256.HashData((this with { Checksum = "" }).Encode())).ToLowerInvariant();

    private void RequireSupported()
    {
        if (Format != FormatName || Version != CurrentVersion)
        {
            throw new ShardwellException($"This program reads {FormatName} version {CurrentVersion}, but the repository says {Format} version {Version}.");
        }

        var acceptable = KeyDerivation == PasswordKey.Algorithm
            && Iterations is >= PasswordKey.MinimumIterations and <= PasswordKey.MaximumIterations
            && IsHex(Salt, PasswordKey.SaltSize)
            && IsHex(WrappedKey, DataKeys.KeySize + ObjectCipher.TagSize)
            && PackTarget is >= 4096 and <= 512 * 1024 * 1024
            && Chunker.IsValid;
        if (!acceptable)
        {
            throw new DamagedObjectException("config.json", "a setting is outside the range this program accepts");
        }
    }

    private static bool IsHex(string text, int bytes) => text.Length == bytes * 2 && text.All(char.IsAsciiHexDigitLower);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RepositoryConfig))]
internal sealed partial class ConfigJson : JsonSerializerContext;
