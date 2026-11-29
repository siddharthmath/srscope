using System.Net;

namespace SRScope.Protocol.Cli;

public sealed class CliEventSink : IEventSink
{
    private readonly IEventSink _inner;
    private readonly TextWriter _writer;
    private readonly bool _color;
    private readonly object _gate = new();

    public CliEventSink(TextWriter writer, bool color, params IEventSink[] sinks)
    {
        _writer = writer;
        _color = color;
        _inner = new CompositeEventSink(sinks);
    }

    public void Emit(ProtocolEvent e)
    {
        _inner.Emit(e);
        lock (_gate)
        {
            string seq = e.Seq?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-";
            string win = e.WindowStart is int start && e.WindowEnd is int end ? $"[{start}..{end}]" : "-";
            string header = e.HeaderHex is { Length: > 12 } hex ? hex[..12] + "…" : e.HeaderHex ?? "-";
            string line = $"{DateTimeOffset.Now:HH:mm:ss.fff}  {e.Node.ToUpperInvariant(),-3}  {e.Kind,-18} seq={seq}  len={e.Length}  win={win}  hdr={header}";
            if (!string.IsNullOrEmpty(e.Note)) line += $"  {e.Note}";
            ConsoleColor? color = e.Kind switch
            {
                EventKind.PacketSent or EventKind.PacketRetransmitted or EventKind.PacketReceived => ConsoleColor.Blue,
                EventKind.AckReceived or EventKind.AckSent => ConsoleColor.Green,
                EventKind.TimerExpired or EventKind.ProxyDropped => ConsoleColor.Yellow,
                EventKind.TransferFailed or EventKind.ChecksumFailed => ConsoleColor.Red,
                _ => null
            };
            try
            {
                if (_color && ReferenceEquals(_writer, Console.Out) && color is not null) Console.ForegroundColor = color.Value;
                _writer.WriteLine(line);
            }
            finally { if (_color && ReferenceEquals(_writer, Console.Out)) Console.ResetColor(); }
        }
    }
}
