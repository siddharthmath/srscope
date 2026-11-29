using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using SRScope.Protocol;

namespace SRScope.Dashboard;

public sealed record StoredEvent(long Id, long RunId, DateTimeOffset Ts, string Node, string Kind, int? Seq, string Json);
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
    public long? GetSettingLong(string key) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="SELECT value FROM settings WHERE key=$k"; q.Parameters.AddWithValue("$k",key); return long.TryParse(q.ExecuteScalar() as string,out long n)?n:null; }
    public string? GetSetting(string key) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="SELECT value FROM settings WHERE key=$k"; q.Parameters.AddWithValue("$k",key); return q.ExecuteScalar() as string; }
    public void SetSetting(string key,string value) { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v"; q.Parameters.AddWithValue("$k",key);q.Parameters.AddWithValue("$v",value);q.ExecuteNonQuery(); }
    public long CreateRun(string? name,string mode="SelectiveRepeat") { using var c=Open(); using var q=c.CreateCommand(); q.CommandText="INSERT INTO runs(name,started_at,mode) VALUES($n,$t,$m); SELECT last_insert_rowid();"; q.Parameters.AddWithValue("$n",name??"Run");q.Parameters.AddWithValue("$t",DateTimeOffset.UtcNow.ToString("O"));q.Parameters.AddWithValue("$m",mode); long id=(long)q.ExecuteScalar()!; SetSetting("currentRun",id.ToString()); using var prune=c.CreateCommand();prune.CommandText="DELETE FROM runs WHERE id NOT IN (SELECT id FROM runs ORDER BY id DESC LIMIT 50)";prune.ExecuteNonQuery();return id; }
    public long CurrentRun => GetSettingLong("currentRun") ?? CreateRun("Default");
    public IReadOnlyList<object> Runs() { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT id,name,started_at,mode FROM runs ORDER BY id DESC";using var r=q.ExecuteReader();var rows=new List<object>();while(r.Read())rows.Add(new{id=r.GetInt64(0),name=r.GetString(1),startedAt=r.GetString(2),mode=r.GetString(3)});return rows; }
    public long CountEvents() { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT COUNT(*) FROM events";return (long)q.ExecuteScalar()!; }
    public IReadOnlyList<StoredEvent> ReadEvents(long run,long after,int limit) { using var c=Open();using var q=c.CreateCommand();q.CommandText="SELECT id,run_id,ts,node,kind,seq,json FROM events WHERE run_id=$r AND id>$a ORDER BY id LIMIT $l";q.Parameters.AddWithValue("$r",run);q.Parameters.AddWithValue("$a",after);q.Parameters.AddWithValue("$l",limit);using var r=q.ExecuteReader();var list=new List<StoredEvent>();while(r.Read())list.Add(new(r.GetInt64(0),r.GetInt64(1),DateTimeOffset.Parse(r.GetString(2)),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetInt32(5),r.GetString(6)));return list; }
    public IReadOnlyList<StoredEvent> WriteBatch(IReadOnlyList<ProtocolEvent> events) { if(events.Count==0)return [];long run=CurrentRun;using var c=Open();using var tx=c.BeginTransaction();var stored=new List<StoredEvent>(events.Count);foreach(var e in events){using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="INSERT INTO events(run_id,ts,node,kind,seq,json) VALUES($r,$t,$n,$k,$s,$j); SELECT last_insert_rowid();";q.Parameters.AddWithValue("$r",run);q.Parameters.AddWithValue("$t",e.Ts.ToString("O"));q.Parameters.AddWithValue("$n",e.Node);q.Parameters.AddWithValue("$k",e.Kind.ToString());q.Parameters.AddWithValue("$s",(object?)e.Seq??DBNull.Value);string json=EventJson.Serialize(e);q.Parameters.AddWithValue("$j",json);stored.Add(new((long)q.ExecuteScalar()!,run,e.Ts,e.Node,e.Kind.ToString(),e.Seq,json));}tx.Commit();return stored; }
}
public sealed class EventPipeline(RunStore store,IHubContext<EventHub> hub) : BackgroundService, IEventSink
{
    private readonly Channel<ProtocolEvent> _channel=Channel.CreateBounded<ProtocolEvent>(new BoundedChannelOptions(10_000){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true,SingleWriter=false});
    public void Emit(ProtocolEvent e){try{_channel.Writer.TryWrite(e);}catch{}}
    public void Emit(IEnumerable<ProtocolEvent> events){foreach(var e in events)Emit(e);}
    protected override async Task ExecuteAsync(CancellationToken stoppingToken){var batch=new List<ProtocolEvent>(200);while(await _channel.Reader.WaitToReadAsync(stoppingToken)){batch.Clear();if(_channel.Reader.TryRead(out var first))batch.Add(first);if(batch.Count>0)await Task.Delay(50,stoppingToken);while(batch.Count<200&&_channel.Reader.TryRead(out var e))batch.Add(e);foreach(var row in store.WriteBatch(batch))await hub.Clients.All.SendAsync("event",row,stoppingToken);}}
}
public sealed class EventHub : Hub { }
