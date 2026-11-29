namespace SRScope.Protocol;

public sealed record RxResult(byte[]? Ack, IReadOnlyList<ReadOnlyMemory<byte>> Delivered, bool FinDelivered);

public interface IReceiverCore
{
    RxResult OnDatagram(ReadOnlySpan<byte> raw, long nowMs);
}
