namespace SRScope.Protocol;

public static class ProtocolFactory
{
    public static IReceiverCore CreateReceiver(SrOptions o, IEventSink sink)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.Validate();
        return o.Mode switch
        {
            ProtocolMode.SelectiveRepeat => new SrReceiverCore(o, sink),
            ProtocolMode.GoBackN => throw new NotSupportedException("Go-Back-N receiver is not available until spec 09."),
            _ => throw new ArgumentException("Must be a defined protocol mode.", nameof(o))
        };
    }

    public static ISenderCore CreateSender(SrOptions o, IEventSink sink, ChunkReader chunks)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.Validate();
        return o.Mode switch
        {
            ProtocolMode.SelectiveRepeat => new SrSenderCore(o, sink, chunks),
            ProtocolMode.GoBackN => throw new NotSupportedException("Go-Back-N sender is not available until spec 09."),
            _ => throw new ArgumentException("Must be a defined protocol mode.", nameof(o))
        };
    }
}
