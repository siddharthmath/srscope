using SRScope.Protocol;

namespace SRScope.Protocol.Tests;

public sealed class PacketCodecTests
{
    [Fact]
    public void Compute_Rfc1071Vector_MatchesExpected()
    {
        byte[] data = [0x00, 0x01, 0xf2, 0x03, 0xf4, 0xf5, 0xf6, 0xf7];
        Assert.Equal((ushort)0x220d, Checksum16.Compute(data));
    }

    [Fact]
    public void Compute_OddAndEmptyInputs_MatchesExpected()
    {
        Assert.Equal((ushort)0xffff, Checksum16.Compute(ReadOnlySpan<byte>.Empty));
        Assert.Equal(unchecked((ushort)~0x0100), Checksum16.Compute(new byte[] { 0x01 }));
    }

    [Theory]
    [InlineData(PacketType.Data)]
    [InlineData(PacketType.Ack)]
    [InlineData(PacketType.Fin)]
    public void EncodeAndTryDecode_ValidPacket_RoundTrips(PacketType type)
    {
        foreach (int length in type == PacketType.Ack ? new[] { 0 } : new[] { 0, 1, 255, 512 })
        {
            byte[] payload = Enumerable.Range(0, length).Select(i => (byte)i).ToArray();
            Packet source = new(type, 0x1234, payload);

            byte[] raw = PacketCodec.Encode(source);

            Assert.True(PacketCodec.TryDecode(raw, out Packet decoded));
            Assert.Equal(source.Type, decoded.Type);
            Assert.Equal(source.Seq, decoded.Seq);
            Assert.True(payload.AsSpan().SequenceEqual(decoded.Payload.Span));
            Assert.Equal((ushort)0, Checksum16.Compute(raw));
        }
    }

    [Fact]
    public void Encode_PayloadExceedsMaximum_ThrowsArgumentException() =>
        Assert.Throws<ArgumentException>(() => PacketCodec.Encode(new Packet(PacketType.Data, 0, new byte[513])));

    [Fact]
    public void TryDecode_SingleBitFlipped_RejectsEveryBit()
    {
        byte[] original = PacketCodec.Encode(new Packet(PacketType.Data, 7, Enumerable.Range(0, 57).Select(i => (byte)i).ToArray()));
        Assert.Equal(64, original.Length);

        for (int bit = 0; bit < original.Length * 8; bit++)
        {
            byte[] changed = (byte[])original.Clone();
            changed[bit / 8] ^= (byte)(1 << (bit % 8));
            Assert.False(PacketCodec.TryDecode(changed, out _));
        }
    }

    [Fact]
    public void TryDecode_InvalidDatagrams_ReturnsFalse()
    {
        byte[][] cases =
        [
            new byte[6],
            MakeHeader(0, 0),
            MakeHeader(4, 0),
            MakeHeader(1, 513),
            MakeHeader(1, 1),
            new byte[8]
        ];

        foreach (byte[] raw in cases)
            Assert.False(PacketCodec.TryDecode(raw, out _));
    }

    [Fact]
    public void TryPeek_ValidHeader_ReturnsTypeAndSequence()
    {
        byte[] raw = PacketCodec.Encode(new Packet(PacketType.Fin, 0xabcd, new byte[] { 1, 2 }));
        Assert.True(PacketCodec.TryPeek(raw, out PacketType type, out ushort seq));
        Assert.Equal(PacketType.Fin, type);
        Assert.Equal((ushort)0xabcd, seq);
    }

    [Fact]
    public void SeqMath_WrapsWithinSequenceSpace()
    {
        Assert.Equal(4, SeqMath.Dist(14, 2, 16));
        Assert.Equal(1, SeqMath.Add(14, 3, 16));
        for (int seq = 0; seq < 16; seq++)
            Assert.Equal(seq >= 14 || seq <= 5, SeqMath.InWindow(seq, 14, 8, 16));
    }

    [Fact]
    public void TryDecodeAndTryPeek_SeededRandomInputs_NeverThrow()
    {
        Random random = new(1071);
        for (int i = 0; i < 10_000; i++)
        {
            byte[] raw = new byte[random.Next(0, 800)];
            random.NextBytes(raw);
            _ = PacketCodec.TryDecode(raw, out _);
            _ = PacketCodec.TryPeek(raw, out _, out _);
        }
    }

    private static byte[] MakeHeader(byte type, ushort length)
    {
        byte[] raw = new byte[PacketCodec.HeaderSize];
        raw[0] = type;
        raw[3] = (byte)(length >> 8);
        raw[4] = (byte)length;
        return raw;
    }
}
