namespace SRScope.Protocol;

public interface IEventSink { void Emit(ProtocolEvent e); }

public sealed class ConsoleEventSink(TextWriter writer, bool color) : IEventSink
{
    private readonly object _gate = new();
    public void Emit(ProtocolEvent e)
    {
        lock (_gate)
        {
            ConsoleColor old = Console.ForegroundColor;
            try
            {
                if (color && ReferenceEquals(writer, Console.Out)) Console.ForegroundColor = e.Kind is EventKind.TransferFailed or EventKind.ChecksumFailed ? ConsoleColor.Red : ConsoleColor.Gray;
                writer.WriteLine($"{e.Ts:O} {e.Node} {e.Kind} {EventJson.Serialize(e)}");
            }
            finally { if (color && ReferenceEquals(writer, Console.Out)) Console.ForegroundColor = old; }
        }
    }
}

public sealed class JsonLinesEventSink : IEventSink, IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    public JsonLinesEventSink(string path) => _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read));
    public void Emit(ProtocolEvent e) { lock (_gate) { _writer.WriteLine(EventJson.Serialize(e)); _writer.Flush(); } }
    public void Dispose() { lock (_gate) _writer.Dispose(); }
}

public sealed class CompositeEventSink(params IEventSink[] sinks) : IEventSink
{
    public void Emit(ProtocolEvent e) { foreach (IEventSink sink in sinks) { try { sink.Emit(e); } catch { } } }
}

public sealed class NullEventSink : IEventSink
{
    public static NullEventSink Instance { get; } = new();
    private NullEventSink() { }
    public void Emit(ProtocolEvent e) { }
}
