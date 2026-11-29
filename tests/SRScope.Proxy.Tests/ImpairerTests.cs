using System.Numerics;
using SRScope.Proxy;
using SRScope.Protocol;

namespace SRScope.Proxy.Tests;

public sealed class ImpairerTests
{
    private static readonly byte[] Valid = PacketCodec.Encode(new Packet(PacketType.Data, 17, new byte[] { 1, 2, 3 }));

    [Fact]
    public void Plan_SeededLoss_TracksConfiguredPercentage()
    {
        int dropped = Enumerable.Range(0, 10_000).Count(i => Impairer.Plan(Valid, new ProxyRules(LossPct: 30), new Random(i)).Count == 0);
        Assert.InRange(dropped, 2700, 3300);
        Assert.Single(Impairer.Plan(Valid, new ProxyRules(), new Random(1)));
        Assert.Empty(Impairer.Plan(Valid, new ProxyRules(LossPct: 100), new Random(1)));
    }

    [Fact]
    public void Plan_CorruptionAndDuplication_AreApplied()
    {
        IReadOnlyList<Delivery> result = Impairer.Plan(Valid, new ProxyRules(DuplicatePct: 100, CorruptPct: 100), new Random(2));
        Assert.Equal(2, result.Count);
        Assert.Equal(1, Valid.Zip(result[0].Data, (a, b) => BitOperations.PopCount((uint)(a ^ b))).Sum());
        Assert.False(PacketCodec.TryDecode(result[0].Data, out _));
        Assert.True(result[1].Duplicate);
        Assert.InRange(result[0].DelayMs, 0, int.MaxValue);
    }

    [Fact]
    public void Plan_JitterAndReorder_DelayNeverNegative()
    {
        for (int seed = 0; seed < 100; seed++)
            Assert.All(Impairer.Plan(Valid, new ProxyRules(DelayMs: 0, JitterMs: 100, ReorderPct: 100), new Random(seed)), d => Assert.True(d.DelayMs >= 0 && d.Reordered));
    }

    [Fact]
    public void ProxyRules_InvalidValues_Throw()
    {
        Assert.Throws<ArgumentException>(() => new ProxyRules(LossPct: 101).Validate());
        Assert.Throws<ArgumentException>(() => new ProxyRules(DelayMs: 10_001).Validate());
        Assert.Throws<ArgumentException>(() => new ProxyRules(JitterMs: -1).Validate());
    }
}
