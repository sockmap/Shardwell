using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shardwell.Core;

[JsonConverter(typeof(Id256JsonConverter))]
public readonly record struct Id256 : IComparable<Id256>
{
    public const int Size = 32;
    public const int HexLength = Size * 2;

    private readonly ulong first;
    private readonly ulong second;
    private readonly ulong third;
    private readonly ulong fourth;

    public Id256(ReadOnlySpan<byte> bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(bytes.Length, Size);
        first = BinaryPrimitives.ReadUInt64BigEndian(bytes);
        second = BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]);
        third = BinaryPrimitives.ReadUInt64BigEndian(bytes[16..]);
        fourth = BinaryPrimitives.ReadUInt64BigEndian(bytes[24..]);
    }

    public static Id256 CreateRandom()
    {
        Span<byte> bytes = stackalloc byte[Size];
        RandomNumberGenerator.Fill(bytes);
        return new Id256(bytes);
    }

    public static bool TryParse(string? text, out Id256 id)
    {
        id = default;
        if (text is null || text.Length != HexLength || !text.All(char.IsAsciiHexDigitLower))
        {
            return false;
        }

        id = new Id256(Convert.FromHexString(text));
        return true;
    }

    public void CopyTo(Span<byte> destination)
    {
        BinaryPrimitives.WriteUInt64BigEndian(destination, first);
        BinaryPrimitives.WriteUInt64BigEndian(destination[8..], second);
        BinaryPrimitives.WriteUInt64BigEndian(destination[16..], third);
        BinaryPrimitives.WriteUInt64BigEndian(destination[24..], fourth);
    }

    public byte[] ToArray()
    {
        var bytes = new byte[Size];
        CopyTo(bytes);
        return bytes;
    }

    public int CompareTo(Id256 other) =>
        (first, second, third, fourth).CompareTo((other.first, other.second, other.third, other.fourth));

    public static bool operator <(Id256 left, Id256 right) => left.CompareTo(right) < 0;

    public static bool operator >(Id256 left, Id256 right) => left.CompareTo(right) > 0;

    public static bool operator <=(Id256 left, Id256 right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Id256 left, Id256 right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{first:x16}{second:x16}{third:x16}{fourth:x16}";

    public string ToShortString() => ToString()[..12];
}

public sealed class Id256JsonConverter : JsonConverter<Id256>
{
    public override Id256 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Id256.TryParse(reader.GetString(), out var id) ? id : throw new JsonException("Expected 64 lowercase hex digits.");

    public override void Write(Utf8JsonWriter writer, Id256 value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}
