using System.Net;
using System.Net.Sockets;

namespace SRScope.Protocol;

public sealed class UdpTransport : ITransport
{
    private readonly UdpClient _client;
    private readonly object _peerGate = new();
    private readonly bool _learnPeer;
    private IPEndPoint? _peer;
    public int LocalPort => ((IPEndPoint)_client.Client.LocalEndPoint!).Port;

    public UdpTransport(int localPort, IPEndPoint? remote)
    {
        _client = new UdpClient(new IPEndPoint(IPAddress.Any, localPort));
        _client.Client.ReceiveBufferSize = 1 << 20;
        _peer = remote;
        _learnPeer = remote is null;
        if (OperatingSystem.IsWindows())
        {
            try { _client.Client.IOControl(unchecked((int)0x9800000C), new byte[] { 0 }, null); }
            catch (SocketException) { }
        }
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken ct)
    {
        IPEndPoint? peer;
        lock (_peerGate) peer = _peer;
        if (peer is null) return;
        await _client.SendAsync(datagram, peer, ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]> ReceiveAsync(CancellationToken ct)
    {
        while (true)
        {
            try
            {
                UdpReceiveResult result = await _client.ReceiveAsync(ct).ConfigureAwait(false);
                if (_learnPeer) lock (_peerGate) _peer = result.RemoteEndPoint;
                return result.Buffer;
            }
            catch (SocketException ex) when (OperatingSystem.IsWindows() && ex.SocketErrorCode == SocketError.ConnectionReset) { }
        }
    }

    public ValueTask DisposeAsync() { _client.Dispose(); return ValueTask.CompletedTask; }
}
