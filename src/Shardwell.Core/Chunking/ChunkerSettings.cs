using System.Numerics;
using System.Text.Json.Serialization;

namespace Shardwell.Core.Chunking;

public sealed record ChunkerSettings(int Minimum, int Average, int Maximum)
{
    public static ChunkerSettings Default { get; } = new(256 * 1024, 1024 * 1024, 4 * 1024 * 1024);

    [JsonIgnore]
    public bool IsValid =>
        Minimum >= 64
        && Average >= 256
        && Minimum < Average
        && Average < Maximum
        && Maximum <= 64 * 1024 * 1024
        && BitOperations.IsPow2(Average);
}
