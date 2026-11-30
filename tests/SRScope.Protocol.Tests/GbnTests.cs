using System.Security.Cryptography;
using SRScope.Protocol;
using SRScope.Protocol.Tests.Sim;

namespace SRScope.Protocol.Tests;

public sealed class GbnTests
{
    [Fact]
    public void GbnAck_CumulativelySlidesWindow()
    {
        var events=new List<ProtocolEvent>();var sender=new GbnSenderCore(new SrOptions{Mode=ProtocolMode.GoBackN,WindowSize=3},new Sink(events),new ChunkReader(new MemoryStream(new byte[40]),10));
        sender.Pump(0);sender.OnDatagram(PacketCodec.Encode(new Packet(PacketType.Ack,1,ReadOnlyMemory<byte>.Empty)),1);
        Assert.Equal(3,events.Count(e=>e.Kind==EventKind.PacketSent));Assert.Contains(events,e=>e.Kind==EventKind.WindowSlid);
        Assert.Single(sender.Pump(2));
    }

    [Fact]
    public void GbnTimer_ResendsWholeWindow()
    {
        var events=new List<ProtocolEvent>();var o=new SrOptions{Mode=ProtocolMode.GoBackN,WindowSize=3,TimeoutMs=20};var sender=new GbnSenderCore(o,new Sink(events),new ChunkReader(new MemoryStream(new byte[30]),10));
        var sent=sender.Pump(0);Assert.Equal(3,sent.Count);var retried=sender.OnTimers(20);Assert.Equal(3,retried.Count);Assert.Equal(3,events.Count(e=>e.Kind==EventKind.PacketRetransmitted));Assert.All(events,e=>Assert.Equal("GBN",e.Mode));
    }

    [Fact]
    public void GbnReceiver_OutOfOrderBeforeFirstDelivery_DoesNotAck()
    {
        var receiver=new GbnReceiverCore(new SrOptions{Mode=ProtocolMode.GoBackN},new Sink([]));var wire=PacketCodec.Encode(new Packet(PacketType.Data,1,new byte[]{1}));Assert.Null(receiver.OnDatagram(wire,0).Ack);
    }

    [Fact]
    public void GbnReceiver_OutOfOrderAfterDelivery_ReacksLastCumulativeAck()
    {
        var events=new List<ProtocolEvent>();var receiver=new GbnReceiverCore(new SrOptions{Mode=ProtocolMode.GoBackN},new Sink(events));
        var first=receiver.OnDatagram(PacketCodec.Encode(new Packet(PacketType.Data,0,new byte[]{1})),0);
        var later=receiver.OnDatagram(PacketCodec.Encode(new Packet(PacketType.Data,2,new byte[]{3})),1);
        Assert.NotNull(first.Ack);Assert.NotNull(later.Ack);Assert.True(PacketCodec.TryDecode(later.Ack!,out Packet ack));Assert.Equal(0,ack.Seq);
        Assert.Contains(events,e=>e.Kind==EventKind.PacketIgnored&&e.Note=="out-of-order discarded");
    }

    [Fact]
    public void GbnSender_WrapsCumulativeAckInSequenceSpace()
    {
        var sender=new GbnSenderCore(new SrOptions{Mode=ProtocolMode.GoBackN,SeqBits=3,WindowSize=7},new Sink([]),new ChunkReader(new MemoryStream(new byte[100]),10));
        for(int i=0;i<7;i++)sender.Pump(i);
        sender.OnDatagram(PacketCodec.Encode(new Packet(PacketType.Ack,6,ReadOnlyMemory<byte>.Empty)),10);
        Assert.Equal(3,sender.Pump(11).Count);
    }

    [Theory]
    [InlineData(0,1)] [InlineData(10,2)] [InlineData(30,3)]
    public void GbnSimulation_Impairment_DeliversIdenticalPayload(int loss,int seed)
    {
        byte[] data=Enumerable.Range(0,100_000).Select(i=>(byte)(i*31)).ToArray();
        foreach(ProtocolMode mode in Enum.GetValues<ProtocolMode>()){var options=new SrOptions{Mode=mode,TimeoutMs=100,MaxRetries=100};var link=new SimLink(seed,loss,delayMs:2);var result=SimRunner.Run(data,options,link);Assert.Equal(SHA256.HashData(data),SHA256.HashData(result.Delivered));}
    }

    [Fact, Trait("Category","Benchmark")]
    public void Benchmark_ThirtyPercentLoss_GbnHasMoreRetransmissions()
    {
        var rows=new List<(int Seed,long GbnRetx,long SrRetx,long GbnMs,long SrMs)>();byte[] data=Enumerable.Range(0,200*256).Select(i=>(byte)(i*17)).ToArray();
        foreach(int seed in Enumerable.Range(1,5)){var gbn=SimRunner.Run(data,new SrOptions{Mode=ProtocolMode.GoBackN,TimeoutMs=100,MaxRetries=100},new SimLink(seed,30));var sr=SimRunner.Run(data,new SrOptions{Mode=ProtocolMode.SelectiveRepeat,TimeoutMs=100,MaxRetries=100},new SimLink(seed,30));long gr=gbn.Events.Count(e=>e.Kind==EventKind.PacketRetransmitted),srR=sr.Events.Count(e=>e.Kind==EventKind.PacketRetransmitted);rows.Add((seed,gr,srR,gbn.ElapsedMs,sr.ElapsedMs));}
        Console.WriteLine("| Seed | GBN retx | SR retx | GBN ms | SR ms |");Console.WriteLine("|---:|---:|---:|---:|---:|");foreach(var r in rows)Console.WriteLine($"| {r.Seed} | {r.GbnRetx} | {r.SrRetx} | {r.GbnMs} | {r.SrMs} |");Assert.All(rows,r=>Assert.True(r.GbnRetx>r.SrRetx,$"seed {r.Seed}: GBN {r.GbnRetx}, SR {r.SrRetx}"));Assert.True(rows.Average(r=>r.SrMs)<=rows.Average(r=>r.GbnMs));
    }

    private sealed class Sink(List<ProtocolEvent> events):IEventSink{public void Emit(ProtocolEvent e)=>events.Add(e);}
}
