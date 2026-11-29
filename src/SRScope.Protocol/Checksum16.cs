namespace SRScope.Protocol;

public static class Checksum16
{
    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        int offset = 0;

        while (offset + 1 < data.Length)
        {
            sum += (uint)((data[offset] << 8) | data[offset + 1]);
            offset += 2;
        }

        if (offset < data.Length)
            sum += (uint)(data[offset] << 8);

        while ((sum >> 16) != 0)
            sum = (sum & 0xffff) + (sum >> 16);

        return (ushort)~sum;
    }
}
