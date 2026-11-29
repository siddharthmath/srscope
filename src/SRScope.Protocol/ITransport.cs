namespace SRScope.Protocol;

public interface ITransport : IAsyncDisposable
{
    ValueTask SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken ct);
    ValueTask<byte[]> ReceiveAsync(CancellationToken ct);
}

public sealed class TransferFailedException(string message) : Exception(message);
