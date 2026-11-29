using System.Net;

namespace SRScope.Proxy;

public interface IDatagramSocket : IAsyncDisposable
{
    ValueTask<(byte[] Data, IPEndPoint From)> ReceiveAsync(CancellationToken ct);
    ValueTask SendToAsync(byte[] data, IPEndPoint to, CancellationToken ct);
}
