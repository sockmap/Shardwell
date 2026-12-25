using System.Numerics;

namespace Shardwell.Core.Chunking;

internal sealed class ContentChunker
{
    private const int NormalizationBits = 2;

    private readonly ulong[] gear;
    private readonly ChunkerSettings settings;
    private readonly byte[] buffer;
    private readonly int strictShift;
    private readonly int relaxedShift;
    private Stream? source;
    private int start;
    private int end;
    private bool sourceEnded;

    public ContentChunker(ulong[] gear, ChunkerSettings settings)
    {
        this.gear = gear;
        this.settings = settings;
        buffer = new byte[Math.Max(settings.Maximum * 2, 64 * 1024)];
        var averageBits = BitOperations.Log2((uint)settings.Average);
        strictShift = 64 - (averageBits + NormalizationBits);
        relaxedShift = 64 - (averageBits - NormalizationBits);
    }

    public void Begin(Stream stream)
    {
        source = stream;
        start = 0;
        end = 0;
        sourceEnded = false;
    }

    public bool TryReadNext(out ReadOnlyMemory<byte> chunk)
    {
        Fill();
        var available = Math.Min(end - start, settings.Maximum);
        if (available == 0)
        {
            chunk = default;
            return false;
        }

        var length = FindBoundary(buffer.AsSpan(start, available));
        chunk = buffer.AsMemory(start, length);
        start += length;
        return true;
    }

    private void Fill()
    {
        if (sourceEnded || end - start >= settings.Maximum)
        {
            return;
        }

        buffer.AsSpan(start, end - start).CopyTo(buffer);
        end -= start;
        start = 0;
        while (end < buffer.Length)
        {
            var read = source!.Read(buffer, end, buffer.Length - end);
            if (read == 0)
            {
                sourceEnded = true;
                return;
            }

            end += read;
        }
    }

    private int FindBoundary(ReadOnlySpan<byte> content)
    {
        if (content.Length <= settings.Minimum)
        {
            return content.Length;
        }

        var hash = 0UL;
        var position = settings.Minimum - Math.Min(settings.Minimum, 64);
        for (; position < settings.Minimum; position++)
        {
            hash = (hash << 1) + gear[content[position]];
        }

        var strictEnd = Math.Min(settings.Average, content.Length);
        for (; position < strictEnd; position++)
        {
            hash = (hash << 1) + gear[content[position]];
            if (hash >> strictShift == 0)
            {
                return position + 1;
            }
        }

        for (; position < content.Length; position++)
        {
            hash = (hash << 1) + gear[content[position]];
            if (hash >> relaxedShift == 0)
            {
                return position + 1;
            }
        }

        return content.Length;
    }
}
