namespace SRScope.Protocol;

public sealed class ChunkReader
{
    private readonly Stream _stream;
    private readonly int _chunkSize;
    private byte[]? _lookahead;
    private bool _initialized;
    private bool _finished;

    public ChunkReader(Stream stream, int chunkSize)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (chunkSize < 1 || chunkSize > PacketCodec.MaxPayload) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        _stream = stream;
        _chunkSize = chunkSize;
    }

    public bool TryRead(out byte[] chunk, out bool isLast)
    {
        if (_finished) { chunk = []; isLast = false; return false; }
        if (!_initialized)
        {
            _lookahead = ReadChunk();
            _initialized = true;
            if (_lookahead is null) { _finished = true; chunk = []; isLast = true; return true; }
        }

        byte[] current = _lookahead!;
        byte[]? next = ReadChunk();
        _lookahead = next;
        isLast = next is null;
        if (isLast) _finished = true;
        chunk = current;
        return true;
    }

    private byte[]? ReadChunk()
    {
        byte[] buffer = new byte[_chunkSize];
        int count = 0;
        while (count < buffer.Length)
        {
            int read = _stream.Read(buffer, count, buffer.Length - count);
            if (read == 0) break;
            count += read;
        }
        return count == 0 ? null : count == buffer.Length ? buffer : buffer.AsSpan(0, count).ToArray();
    }
}
