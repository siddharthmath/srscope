# SPEC 02 — Options, events, sinks, UDP transport · Day 1
Depends: 01 · Branch: `spec-02-abstractions` · Gate: build ✔ + test ✔

## Goal
Everything the protocol cores need around them: configuration, the event model, event sinks and a UDP transport.

## Scope
In: `SrOptions`, `ProtocolEvent`/`EventKind`/`EventJson`, `IEventSink` + Console/JsonLines/Composite/Null sinks, `ITransport`, `UdpTransport`, `TransferFailedException`.
Out: protocol logic (03/04), `HttpEventSink` (07), proxy (06).

## API (namespace `SRScope.Protocol`)
```csharp
public enum ProtocolMode { SelectiveRepeat, GoBackN }            // GoBackN implemented in spec 09
public sealed record SrOptions {
  public int SeqBits { get; init; } = 4;            // 2..15, space = 1<<SeqBits
  public int WindowSize { get; init; } = 8;         // SR ≤ 2^(m−1); GBN ≤ 2^m − 1; ≥ 1
  public int TimeoutMs { get; init; } = 1000;       // 20..60000
  public int MaxRetries { get; init; } = 10;        // 0..100, per packet (GBN: per Sf)
  public int ChunkSize { get; init; } = 256;        // 1..512
  public int IdleTimeoutMs { get; init; } = 30000;  // receiver: silence after first packet
  public ProtocolMode Mode { get; init; } = ProtocolMode.SelectiveRepeat;
  public int Space => 1 << SeqBits;
  public void Validate();     // ArgumentException naming the field and its limit
}
public enum EventKind { TransferStarted, PacketSent, PacketRetransmitted, AckReceived, AckSent, AckIgnored,
  TimerExpired, WindowSlid, PacketReceived, PacketBuffered, PacketDelivered, DuplicateDiscarded,
  ChecksumFailed, PacketIgnored, TransferCompleted, TransferFailed,
  ProxyForwarded, ProxyDropped, ProxyDuplicated, ProxyReordered, ProxyCorrupted }   // Proxy* used by spec 06
public sealed record ProtocolEvent(DateTimeOffset Ts, string Node, EventKind Kind, int? Seq = null, string? Type = null,
  int Length = 0, int Retry = 0, int? WindowStart = null, int? WindowEnd = null, string? HeaderHex = null,
  string? Preview = null, string? Dir = null, string? Mode = null, string? Note = null);
public interface IEventSink { void Emit(ProtocolEvent e); }       // MUST NOT throw or block
public interface ITransport : IAsyncDisposable {
  ValueTask SendAsync(ReadOnlyMemory<byte> datagram, CancellationToken ct);
  ValueTask<byte[]> ReceiveAsync(CancellationToken ct);           // exactly one datagram per call
}
public sealed class TransferFailedException(string message) : Exception(message);
```

## Implementation logic
- `Validate()`: all ranges above; SR window ≤ `1<<(m−1)`, GBN window ≤ `(1<<m)−1`.
- `EventJson.Serialize/Deserialize`: System.Text.Json, camelCase, enums as strings, nulls omitted, one object per line (reused by spec 07).
- `Node` ∈ `sender|receiver|proxy`. `Dir` = `fwd` (sender→receiver) or `rev` (ACK path), set by the proxy only. `Mode` = `SR` or `GBN`.
- `HeaderHex` = the 7 header bytes in lowercase hex (e.g. `01000300e4a1ff`). `Preview` = first 16 payload bytes as `68 65 … | he…` (non-printable → `.`), DATA/FIN only. Never log a full payload.
- Sinks: `ConsoleEventSink(TextWriter, bool color)` prints one line per event; `JsonLinesEventSink(path)` appends and flushes per line under a lock; `CompositeEventSink(params IEventSink[])` catches per-child exceptions; `NullEventSink.Instance`.
- `UdpTransport(int localPort, IPEndPoint? remote)` wraps `UdpClient` bound to `IPAddress.Any`. With `remote == null` it learns the peer from the latest datagram source and replies there; sending with no known peer is a silent drop. `ReceiveBufferSize = 1 << 20`. Exposes `LocalPort`. `ReceiveAsync` uses `UdpClient.ReceiveAsync(ct)`.
- Windows quirk: an ICMP "port unreachable" makes receive throw `SocketException(ConnectionReset)`. On Windows call `socket.IOControl(unchecked((int)0x9800000C), new byte[]{0}, null)` after bind (SIO_UDP_CONNRESET) and ignore that error code in the receive path.

## Rules
- Sinks are thread-safe; one event emits one object.
- The transport knows nothing about packets; cores know nothing about sockets.

## Tests
- `Validate`: m=4 window 9 throws (SR), window 8 ok; GBN m=4 window 15 ok, 16 throws; timeout 5 throws; chunk 513 throws.
- Event JSON round-trip equals the original; null fields omitted; `Kind` serialized as a string.
- JsonLines sink: 8 concurrent writers × 100 events ⇒ 800 lines, each parses.
- Composite: a throwing child does not stop the others.
- `UdpTransport` loopback (ephemeral ports): A→B, B learns the peer and replies to A; two datagrams stay separate; cancelling the token ends `ReceiveAsync` with `OperationCanceledException`.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔ and `dotnet test -c Release` ✔ (no fixed ports in tests).

## References
- UdpClient.ReceiveAsync: https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.udpclient.receiveasync
- Socket.IOControl: https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.socket.iocontrol
- System.Text.Json: https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/overview
