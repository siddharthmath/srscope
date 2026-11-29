using System.Net;

namespace SRScope.Proxy;

public sealed record ProxyRules(double LossPct = 0, int DelayMs = 0, int JitterMs = 0,
    double DuplicatePct = 0, double ReorderPct = 0, double CorruptPct = 0)
{
    public void Validate()
    {
        if (!ValidPercent(LossPct) || !ValidPercent(DuplicatePct) || !ValidPercent(ReorderPct) || !ValidPercent(CorruptPct) ||
            DelayMs is < 0 or > 10_000 || JitterMs is < 0 or > 10_000)
            throw new ArgumentException("Proxy percentages must be 0–100 and delays/jitter 0–10000 ms.");
    }

    private static bool ValidPercent(double value) => double.IsFinite(value) && value is >= 0 and <= 100;
}

public sealed record ProxyConfig(IPEndPoint? Target, ProxyRules Forward, ProxyRules Reverse, int? Seed = null);
public readonly record struct Delivery(int DelayMs, byte[] Data, bool Corrupted, bool Duplicate, bool Reordered);
