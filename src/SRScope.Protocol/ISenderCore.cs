namespace SRScope.Protocol;

public interface ISenderCore
{
    IReadOnlyList<byte[]> Pump(long nowMs);
    void OnDatagram(ReadOnlySpan<byte> raw, long nowMs);
    IReadOnlyList<byte[]> OnTimers(long nowMs);
    long? NextDeadlineMs { get; }
    bool Done { get; }
}
