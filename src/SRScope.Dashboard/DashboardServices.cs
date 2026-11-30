using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using SRScope.Protocol;

namespace SRScope.Dashboard;

public sealed record StoredEvent(long Id, long RunId, DateTimeOffset Ts, string Node, string Kind, int? Seq, string Json);
public sealed record RunSummary(long Id,string Mode,long DataSent,long Retransmissions,long AcksReceived,long Dropped,long Corrupted,long DurationMs,long Bytes,double GoodputKBps,double Efficiency);
public sealed class RunStore
{
    private readonly string _connection;
    public RunStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connection = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        using var c = Open(); using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS runs(id INTEGER PRIMARY KEY, name TEXT NOT NULL, started_at TEXT NOT NULL, mode TEXT NOT NULL); CREATE TABLE IF NOT EXISTS events(id INTEGER PRIMARY KEY AUTOINCREMENT, run_id INTEGER NOT NULL, ts TEXT NOT NULL, node TEXT NOT NULL, kind TEXT NOT NULL, seq INTEGER NULL, json TEXT NOT NULL); CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT NOT NULL); CREATE INDEX IF NOT EXISTS ix_events_run_id ON events(run_id,id);"; cmd.ExecuteNonQuery();
    }
    private SqliteConnection Open() { var c = new SqliteConnection(_connection); c.Open(); return c; }
    public void CheckpointWal() { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="PRAGMA wal_checkpoint(TRUNCATE)"; q.ExecuteNonQuery(); }
    public long? GetSettingLong(string key) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="SELECT value FROM settings WHERE key=$k"; q.Parameters.AddWithValue("$k",key); return long.TryParse(q.ExecuteScalar() as string,out long n)?n:null; }
    public string? GetSetting(string key) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="SELECT value FROM settings WHERE key=$k"; q.Parameters.AddWithValue("$k",key); return q.ExecuteScalar() as string; }
    public void SetSetting(string key,string value) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v"; q.Parameters.AddWithValue("$k",key);q.Parameters.AddWithValue("$v",value);q.ExecuteNonQuery(); }
    public long CreateRun(string? name,string mode="SR") { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="INSERT INTO runs(name,started_at,mode) VALUES($n,$t,$m); SELECT last_insert_rowid();"; q.Parameters.AddWithValue("$n",name??"Run");q.Parameters.AddWithValue("$t",DateTimeOffset.UtcNow.ToString("O"));q.Parameters.AddWithValue("$m",mode); long id=(long)q.ExecuteScalar()!; SetSetting("currentRun",id.ToString()); using var prune=c.CreateCommand();prune.CommandText="DELETE FROM runs WHERE id NOT IN (SELECT id FROM runs ORDER BY id DESC LIMIT 50)";prune.ExecuteNonQuery();return id; }
    public long CurrentRun => GetSettingLong("currentRun") ?? CreateRun("Default");
    public IReadOnlyList<object> Runs() { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT id,name,started_at,mode FROM runs ORDER BY id DESC";using var r=q.ExecuteReader();var rows=new List<object>();while(r.Read())rows.Add(new{id=r.GetInt64(0),name=r.GetString(1),startedAt=r.GetString(2),mode=r.GetString(3)});return rows; }
    public long CountEvents() { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT COUNT(*) FROM events";return (long)q.ExecuteScalar()!; }
    public bool RunCompleted(long id) { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT COUNT(DISTINCT node) FROM events WHERE run_id=$id AND kind='TransferCompleted' AND node IN ('sender','receiver')";q.Parameters.AddWithValue("$id",id);return Convert.ToInt32(q.ExecuteScalar())==2; }
    public RunSummary? Summary(long id) { using var c=Open();using var q=c.CreateCommand();q.CommandText="""
        SELECT r.id,r.mode,
        SUM(CASE WHEN e.kind='PacketSent' THEN 1 ELSE 0 END),SUM(CASE WHEN e.kind='PacketRetransmitted' THEN 1 ELSE 0 END),
        SUM(CASE WHEN e.kind='AckReceived' THEN 1 ELSE 0 END),SUM(CASE WHEN e.kind='ProxyDropped' THEN 1 ELSE 0 END),SUM(CASE WHEN e.kind='ProxyCorrupted' THEN 1 ELSE 0 END),
        CAST(ROUND(COALESCE((SELECT (julianday(MAX(ts))-julianday(MIN(ts)))*86400000 FROM events x WHERE x.run_id=r.id AND x.node='sender' AND x.kind IN ('TransferStarted','TransferCompleted')),0)) AS INTEGER),
        SUM(CASE WHEN e.node='receiver' AND e.kind='PacketDelivered' THEN json_extract(e.json,'$.length') ELSE 0 END),
        SUM(CASE WHEN e.node='receiver' AND e.kind='PacketDelivered' THEN 1 ELSE 0 END)
        FROM runs r LEFT JOIN events e ON e.run_id=r.id WHERE r.id=$id GROUP BY r.id
        """;q.Parameters.AddWithValue("$id",id);using var rd=q.ExecuteReader();if(!rd.Read())return null;long sent=rd.IsDBNull(2)?0:rd.GetInt64(2),retx=rd.IsDBNull(3)?0:rd.GetInt64(3),acks=rd.IsDBNull(4)?0:rd.GetInt64(4),drop=rd.IsDBNull(5)?0:rd.GetInt64(5),corrupt=rd.IsDBNull(6)?0:rd.GetInt64(6),duration=rd.IsDBNull(7)?0:rd.GetInt64(7),bytes=rd.IsDBNull(8)?0:rd.GetInt64(8),unique=rd.IsDBNull(9)?0:rd.GetInt64(9);return new(id,rd.GetString(1),sent,retx,acks,drop,corrupt,duration,bytes,duration>0?bytes/(double)duration:0, sent+retx>0?unique/(double)(sent+retx):0); }
    public IReadOnlyList<StoredEvent> ReadEvents(long run,long after,int limit) { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT id,run_id,ts,node,kind,seq,json FROM events WHERE run_id=$r AND id>$a ORDER BY id LIMIT $l";q.Parameters.AddWithValue("$r",run);q.Parameters.AddWithValue("$a",after);q.Parameters.AddWithValue("$l",limit);using var r=q.ExecuteReader();var list=new List<StoredEvent>();while(r.Read())list.Add(new(r.GetInt64(0),r.GetInt64(1),DateTimeOffset.Parse(r.GetString(2)),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetInt32(5),r.GetString(6)));return list; }
    public IReadOnlyList<StoredEvent> WriteBatch(IReadOnlyList<ProtocolEvent> events) { if(events.Count==0)return [];long run=CurrentRun;using var c=Open();using var tx=c.BeginTransaction();var stored=new List<StoredEvent>(events.Count);foreach(var e in events){using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="INSERT INTO events(run_id,ts,node,kind,seq,json) VALUES($r,$t,$n,$k,$s,$j); SELECT last_insert_rowid();";q.Parameters.AddWithValue("$r",run);q.Parameters.AddWithValue("$t",e.Ts.ToString("O"));q.Parameters.AddWithValue("$n",e.Node);q.Parameters.AddWithValue("$k",e.Kind.ToString());q.Parameters.AddWithValue("$s",(object?)e.Seq??DBNull.Value);string json=EventJson.Serialize(e);q.Parameters.AddWithValue("$j",json);stored.Add(new((long)q.ExecuteScalar()!,run,e.Ts,e.Node,e.Kind.ToString(),e.Seq,json));}tx.Commit();return stored; }
}
public sealed class EventPipeline(RunStore store,IHubContext<EventHub> hub) : BackgroundService, IEventSink
{
    private readonly Channel<ProtocolEvent> _channel=Channel.CreateBounded<ProtocolEvent>(new BoundedChannelOptions(10_000){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true,SingleWriter=false});
    public void Emit(ProtocolEvent e){try{_channel.Writer.TryWrite(e);}catch{}}
    public void Emit(IEnumerable<ProtocolEvent> events){foreach(var e in events)Emit(e);}
    protected override async Task ExecuteAsync(CancellationToken stoppingToken){var batch=new List<ProtocolEvent>(200);while(await _channel.Reader.WaitToReadAsync()){batch.Clear();if(_channel.Reader.TryRead(out var first))batch.Add(first);if(batch.Count>0)await Task.Delay(50);while(batch.Count<200&&_channel.Reader.TryRead(out var e))batch.Add(e);foreach(var row in store.WriteBatch(batch))try{await hub.Clients.All.SendAsync("event",row);}catch(Exception ex) when(ex is InvalidOperationException or ObjectDisposedException){}}}
    public override async Task StopAsync(CancellationToken cancellationToken){_channel.Writer.TryComplete();await base.StopAsync(cancellationToken);store.CheckpointWal();}
}
public sealed class EventHub : Hub { }
