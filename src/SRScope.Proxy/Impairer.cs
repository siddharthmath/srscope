namespace SRScope.Proxy;

public static class Impairer
{
    public static IReadOnlyList<Delivery> Plan(byte[] dgram, ProxyRules rules, Random rng)
    {
        ArgumentNullException.ThrowIfNull(dgram);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(rng);
        rules.Validate();
        if (rng.NextDouble() * 100 < rules.LossPct) return Array.Empty<Delivery>();

        int delay = Math.Max(0, rules.DelayMs + (rules.JitterMs == 0 ? 0 : rng.Next(-rules.JitterMs, rules.JitterMs + 1)));
        bool reordered = rng.NextDouble() * 100 < rules.ReorderPct;
        if (reordered) delay += Math.Max(2 * rules.DelayMs, 60) + rng.Next(0, 40);

        bool corrupted = rng.NextDouble() * 100 < rules.CorruptPct;
        byte[] data = dgram;
        if (corrupted && dgram.Length > 0)
        {
            data = dgram.ToArray();
            int bit = rng.Next(data.Length * 8);
            data[bit / 8] ^= (byte)(1 << (bit % 8));
        }

        bool duplicate = rng.NextDouble() * 100 < rules.DuplicatePct;
        var first = new Delivery(delay, data, corrupted, false, reordered);
        if (!duplicate) return new[] { first };
        return new[] { first, first with { DelayMs = delay + rng.Next(5, 30), Duplicate = true } };
    }
}
