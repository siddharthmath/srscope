using System.Net;
using System.Net.Sockets;

namespace SRScope.Proxy;

public sealed class UdpDatagramSocket : IDatagramSocket
{
    private readonly UdpClient _client;
    public int LocalPort => ((IPEndPoint)_client.Client.LocalEndPoint!).Port;

    public UdpDatagramSocket(int port)
    {
        _client = new UdpClient(new IPEndPoint(IPAddress.Any, port));
        if (OperatingSystem.IsWindows())
        {
            try { _client.Client.IOControl(unchecked((int)0x9800000C), new byte[] { 0 }, null); }
            catch (SocketException) { }
        }
    }

    public async ValueTask<(byte[] Data, IPEndPoint From)> ReceiveAsync(CancellationToken ct)
    {
        while (true)
        {
            try
            {
                UdpReceiveResult result = await _client.ReceiveAsync(ct).ConfigureAwait(false);
                return (result.Buffer, result.RemoteEndPoint);
            }
            catch (SocketException ex) when (OperatingSystem.IsWindows() && ex.SocketErrorCode == SocketError.ConnectionReset) { }
        }
    }

    public async ValueTask SendToAsync(byte[] data, IPEndPoint to, CancellationToken ct) =>
        _ = await _client.SendAsync(data, to, ct).ConfigureAwait(false);

    public ValueTask DisposeAsync() { _client.Dispose(); return ValueTask.CompletedTask; }
}
