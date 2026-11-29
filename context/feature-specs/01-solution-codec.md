# SPEC 01 — Solution scaffold, packet codec, checksum · Day 1
Depends: none · Branch: `spec-01-codec` · Gate: build ✔ + test ✔

## Goal
Create the solution and the fixed wire format (encode, decode, validate) that every later spec uses.

## Scope
In: solution, `Directory.Build.props`, `Packet`, `PacketCodec`, `Checksum16`, `SeqMath`, tests. Out: sockets, windows, events (02+).

## Layout to create
```
dotnet new sln -n SRScope
src/SRScope.Protocol (classlib) · src/SRScope.Sender (console) · src/SRScope.Receiver (console)
tests/SRScope.Protocol.Tests (xunit)   # add all to sln; Sender/Receiver/Tests → reference Protocol
```
Root `Directory.Build.props`: `net8.0`, `Nullable=enable`, `ImplicitUsings=enable`, `LangVersion=12`, `TreatWarningsAsErrors=true`. Also `.gitignore` (`dotnet new gitignore`) and `global.json` (SDK 8.0.x, `rollForward: latestFeature`).

## Wire format (big-endian, header = 7 bytes)
| off | size | field | note |
|---|---|---|---|
| 0 | 1 | Type | 1=DATA, 2=ACK, 3=FIN (FIN = last DATA, carries seq + payload) |
| 1 | 2 | Seq | 0 .. 2^m−1 (m ≤ 15) |
| 3 | 2 | Length | payload bytes 0..512 (ACK = 0) |
| 5 | 2 | Checksum | RFC 1071 over the whole datagram with this field = 0 |
| 7 | n | Payload | datagram size must equal exactly 7 + Length |

## API (namespace `SRScope.Protocol`)
```csharp
public enum PacketType : byte { Data = 1, Ack = 2, Fin = 3 }
public readonly record struct Packet(PacketType Type, ushort Seq, ReadOnlyMemory<byte> Payload);
public static class Checksum16 { public static ushort Compute(ReadOnlySpan<byte> data); }
public static class PacketCodec {
  public const int HeaderSize = 7, MaxPayload = 512;
  public static byte[] Encode(in Packet p);                      // ArgumentException if payload > 512
  public static bool TryDecode(ReadOnlySpan<byte> raw, out Packet p);   // false on bad type/length/checksum
  public static bool TryPeek(ReadOnlySpan<byte> raw, out PacketType t, out ushort seq); // header only (proxy)
}
public static class SeqMath {                                    // modulo `space` = 1 << m
  public static int Add(int a, int b, int space);
  public static int Dist(int from, int to, int space);           // (to−from) mod space, 0..space−1
  public static bool InWindow(int seq, int start, int size, int space) => Dist(start, seq, space) < size;
}
```

## Implementation logic
- `Checksum16`: sum big-endian 16-bit words into `uint`, pad a last odd byte with 0, fold carries (`while (s >> 16 != 0) s = (s & 0xFFFF) + (s >> 16)`), return `(ushort)~s`.
- `Encode`: one allocation; `BinaryPrimitives.WriteUInt16BigEndian` for Seq/Length; copy payload; compute checksum with the field zero; write it.
- A valid datagram satisfies `Compute(wholeDatagram) == 0` (one's-complement property). `TryDecode` uses that, no copying.
- `TryDecode`/`TryPeek` never throw on any input (empty, random, lying Length).
- `Packet` equality compares `ReadOnlyMemory` by reference; tests compare payloads with `SequenceEqual`.
- `Dist = ((to − from) % space + space) % space`.

## Rules
- Checksum, TryDecode, TryPeek, SeqMath: pure static, allocation-free. Do not add fields to the format; `m` is not on the wire (both ends must be configured equally).

## Tests (xunit)
- Checksum: RFC 1071 bytes `00 01 f2 03 f4 f5 f6 f7` ⇒ sum 0xddf2, `Compute` = 0x220d; odd length; empty ⇒ 0xFFFF.
- Round-trip Data/Ack/Fin with payload sizes 0, 1, 255, 512. Flipping ANY single bit of a 64-byte packet ⇒ `TryDecode` false (loop all 512 bits).
- Invalid: 6-byte input, type 0 and 4, Length 513, Length ≠ actual, one extra trailing byte ⇒ false, no exception.
- SeqMath wrap (space 16): start 14, size 8 contains 0..5 and excludes 6; `Dist(14,2,16)=4`.
- Fuzz: 10 000 seeded random buffers never throw.

## Outcomes / Done when
- `dotnet build -c Release -warnaserror` ✔ and `dotnet test -c Release` ✔; layout exactly as above; tracker updated.

## References
- RFC 1071 Internet checksum: https://www.rfc-editor.org/rfc/rfc1071
- BinaryPrimitives: https://learn.microsoft.com/en-us/dotnet/api/system.buffers.binary.binaryprimitives
- xUnit getting started: https://xunit.net/docs/getting-started/v2/getting-started
- Selective Repeat ARQ (sequence space rule): https://en.wikipedia.org/wiki/Selective_Repeat_ARQ
