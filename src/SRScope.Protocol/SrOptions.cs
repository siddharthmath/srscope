namespace SRScope.Protocol;

public enum ProtocolMode { SelectiveRepeat, GoBackN }

public sealed record SrOptions
{
    public int SeqBits { get; init; } = 4;
    public int WindowSize { get; init; } = 8;
    public int TimeoutMs { get; init; } = 1000;
    public int MaxRetries { get; init; } = 10;
    public int ChunkSize { get; init; } = 256;
    public int IdleTimeoutMs { get; init; } = 30000;
    public ProtocolMode Mode { get; init; } = ProtocolMode.SelectiveRepeat;
    public int Space => 1 << SeqBits;

    public void Validate()
    {
        if (SeqBits is < 2 or > 15) throw new ArgumentException("Must be between 2 and 15.", nameof(SeqBits));
        int maxWindow = Mode switch
        {
            ProtocolMode.SelectiveRepeat => 1 << (SeqBits - 1),
            ProtocolMode.GoBackN => (1 << SeqBits) - 1,
            _ => throw new ArgumentException("Must be a defined protocol mode.", nameof(Mode))
        };
        if (WindowSize < 1 || WindowSize > maxWindow) throw new ArgumentException($"Must be between 1 and {maxWindow} for {Mode}.", nameof(WindowSize));
        if (TimeoutMs is < 20 or > 60000) throw new ArgumentException("Must be between 20 and 60000.", nameof(TimeoutMs));
        if (MaxRetries is < 0 or > 100) throw new ArgumentException("Must be between 0 and 100.", nameof(MaxRetries));
        if (ChunkSize is < 1 or > 512) throw new ArgumentException("Must be between 1 and 512.", nameof(ChunkSize));
        if (IdleTimeoutMs < 1) throw new ArgumentException("Must be at least 1.", nameof(IdleTimeoutMs));
    }
}
