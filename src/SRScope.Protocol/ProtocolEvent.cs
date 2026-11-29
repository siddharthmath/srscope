using System.Text.Json;
using System.Text.Json.Serialization;

namespace SRScope.Protocol;

public enum EventKind
{
    TransferStarted, PacketSent, PacketRetransmitted, AckReceived, AckSent, AckIgnored,
    TimerExpired, WindowSlid, PacketReceived, PacketBuffered, PacketDelivered, DuplicateDiscarded,
    ChecksumFailed, PacketIgnored, TransferCompleted, TransferFailed,
    ProxyForwarded, ProxyDropped, ProxyDuplicated, ProxyReordered, ProxyCorrupted
}

public sealed record ProtocolEvent(DateTimeOffset Ts, string Node, EventKind Kind, int? Seq = null, string? Type = null,
    int Length = 0, int Retry = 0, int? WindowStart = null, int? WindowEnd = null, string? HeaderHex = null,
    string? Preview = null, string? Dir = null, string? Mode = null, string? Note = null);

public static class EventJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize(ProtocolEvent e) => JsonSerializer.Serialize(e, Options);
    public static ProtocolEvent Deserialize(string json) => JsonSerializer.Deserialize<ProtocolEvent>(json, Options)
        ?? throw new JsonException("Event JSON was null.");
}
