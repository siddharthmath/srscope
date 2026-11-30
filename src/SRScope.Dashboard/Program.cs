using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.SignalR;
using SRScope.Dashboard;
using SRScope.Protocol;
using SRScope.Proxy;

if (args.Contains("--healthcheck", StringComparer.Ordinal))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        using var response = await client.GetAsync("http://127.0.0.1:8080/healthz");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException) { return 1; }
    catch (TaskCanceledException) { return 1; }
}

var builder=WebApplication.CreateBuilder(args);
string bindUrls=Environment.GetEnvironmentVariable("ASPNETCORE_URLS")??"http://0.0.0.0:8080";
if (builder.Environment.IsProduction() && BindsNonLocalhost(bindUrls) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SRSCOPE_TOKEN")))
    throw new InvalidOperationException("SRSCOPE_TOKEN is required in Production when binding to a non-localhost address.");
builder.WebHost.UseUrls(bindUrls);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
builder.Services.Configure<JsonOptions>(o=>o.SerializerOptions.PropertyNamingPolicy=JsonNamingPolicy.CamelCase);
string db=Environment.GetEnvironmentVariable("SRSCOPE_DB")??"./data/srscope.db";
builder.Services.AddSingleton(new RunStore(db));builder.Services.AddSignalR();builder.Services.AddSingleton<EventPipeline>();builder.Services.AddHostedService(sp=>sp.GetRequiredService<EventPipeline>());builder.Services.AddSingleton<ProxyHost>();builder.Services.AddHostedService(sp=>sp.GetRequiredService<ProxyHost>());builder.Services.AddSingleton<DemoRunner>();
var app=builder.Build();
app.Use(async(ctx,next)=>{ctx.Response.Headers.XContentTypeOptions="nosniff";if(ctx.Request.Method is "POST" or "PUT" && Environment.GetEnvironmentVariable("SRSCOPE_TOKEN") is string token){string? supplied=ctx.Request.Headers["X-Token"].FirstOrDefault();byte[] a=Encoding.UTF8.GetBytes(token),b=Encoding.UTF8.GetBytes(supplied??"");if(!CryptographicOperations.FixedTimeEquals(a,b)){ctx.Response.StatusCode=401;return;}}await next();});
app.Use(async(ctx,next)=>{ctx.Response.Headers.ContentSecurityPolicy="default-src 'self'; connect-src 'self' ws: wss:; img-src 'self' data:";await next();});
app.UseDefaultFiles();app.UseStaticFiles();
app.Use(async(ctx,next)=>{if(ctx.Request.Method=="POST"&&ctx.Request.Path=="/api/events"&&ctx.Request.ContentLength>256*1024){ctx.Response.StatusCode=413;return;}await next();});
app.MapHub<EventHub>("/hub");
app.MapPost("/api/events",async(HttpRequest request,EventPipeline pipeline)=>{if(request.ContentLength is >262144)return Results.StatusCode(413);byte[] body=new byte[262145];int used=0;while(used<body.Length){int read=await request.Body.ReadAsync(body.AsMemory(used,body.Length-used));if(read==0)break;used+=read;}if(used>262144)return Results.StatusCode(413);ProtocolEvent[]? events;try{events=JsonSerializer.Deserialize<ProtocolEvent[]>(body.AsSpan(0,used),new JsonSerializerOptions(JsonSerializerDefaults.Web){Converters={new System.Text.Json.Serialization.JsonStringEnumConverter()}});}catch(JsonException){return Results.BadRequest();}if(events is null||events.Length>500)return Results.BadRequest();foreach(var e in events){if(e.Node is not("sender" or "receiver" or "proxy"))return Results.BadRequest();}pipeline.Emit(events.Select(e=>e with{Note=EventValidation.Clamp(e.Note),Preview=EventValidation.Clamp(e.Preview)}));return Results.Accepted();});
app.MapPost("/api/runs",async(HttpRequest req,RunStore store,IHubContext<EventHub> hub)=>{string? name=null,mode="SR";if(req.ContentLength>0){try{using var doc=await JsonDocument.ParseAsync(req.Body);if(doc.RootElement.TryGetProperty("name",out var n)&&n.ValueKind==JsonValueKind.String)name=n.GetString();if(doc.RootElement.TryGetProperty("mode",out var m)&&m.ValueKind==JsonValueKind.String)mode=m.GetString();}catch(JsonException){return Results.BadRequest();}}if(mode is not("SR" or "GBN"))return Results.BadRequest();long id=store.CreateRun(name,mode);await hub.Clients.All.SendAsync("run",new{id,name=name??"Run",mode});return Results.Ok(new{id,name=name??"Run",mode});});
app.MapGet("/api/runs",(RunStore s)=>Results.Ok(s.Runs()));
app.MapGet("/api/runs/{id:long}/events",(long id,long? after,int? limit,RunStore s)=>Results.Ok(s.ReadEvents(id,Math.Max(0,after??0),Math.Clamp(limit??200,1,2000))));
app.MapGet("/api/runs/{id:long}/summary",(long id,RunStore s)=>s.Summary(id) is { } summary?Results.Ok(summary):Results.NotFound());
app.MapGet("/api/compare",(long a,long b,RunStore s)=>{var left=s.Summary(a);var right=s.Summary(b);if(left is null||right is null)return Results.NotFound();double saved=left.Retransmissions==0?0:(left.Retransmissions-right.Retransmissions)*100.0/left.Retransmissions;return Results.Ok(new{a=left,b=right,retxSavedPct=saved});});
app.MapGet("/api/proxy",(ProxyHost p)=>Results.Ok(ProxyConfigInput.FromConfig(p.Config)));
app.MapPut("/api/proxy",async(ProxyConfigInput input,ProxyHost p,IHubContext<EventHub> hub)=>{try{var cfg=input.ToConfig();cfg.Forward.Validate();cfg.Reverse.Validate();p.Config=cfg;await hub.Clients.All.SendAsync("proxy",input);return Results.Ok(input);}catch(Exception ex) when(ex is ArgumentException or FormatException){return Results.BadRequest();}});
app.MapPost("/api/demo",async(DemoRequest request,DemoRunner demo)=>{if(request.LossPct is <0 or >100)return Results.BadRequest();long run=await demo.StartAsync(request.Text??"SRScope demo transfer",request.LossPct??20);return Results.Accepted(value:new{id=run});});
app.MapPost("/api/demo/compare",async(CompareDemoRequest request,DemoRunner demo)=>{if(request.LossPct is <0 or >100)return Results.BadRequest();var ids=await demo.StartCompareAsync(request.LossPct??20,request.Seed??123);return Results.Accepted(value:new{gbn=ids.Gbn,sr=ids.Sr});});
app.MapGet("/healthz",(RunStore s)=>Results.Ok(new{status="ok",run=s.CurrentRun,events=s.CountEvents()}));
static bool BindsNonLocalhost(string urls) => urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(url =>
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return true;
    string host = uri.Host.Trim('[', ']');
    return host is not ("localhost" or "127.0.0.1" or "::1");
});
await app.RunAsync();
return 0;
public partial class Program { }
public static class EventValidation { public static string? Clamp(string? value)=>value is {Length:>200}?value[..200]:value; }
public sealed record DemoRequest(string? Text,double? LossPct);
public sealed record CompareDemoRequest(double? LossPct,int? Seed);
public sealed record ProxyConfigInput(string? TargetHost,int? TargetPort,ProxyRules? Forward,ProxyRules? Reverse,int? Seed)
{
    public ProxyConfig ToConfig()
    {
        if(Forward is null||Reverse is null)throw new ArgumentException("Forward and reverse rules are required.");
        if(TargetHost is null&&TargetPort is not null)throw new ArgumentException("Target port requires a target host.");
        if(TargetPort is <1 or >65535)throw new ArgumentException("Target port must be from 1 to 65535.");
        IPAddress? address=TargetHost is null?null:IPAddress.Parse(TargetHost);
        return new(address is null?null:new IPEndPoint(address,TargetPort??5000),Forward,Reverse,Seed);
    }

    public static ProxyConfigInput FromConfig(ProxyConfig config) => new(
        config.Target?.Address.ToString(), config.Target?.Port, config.Forward, config.Reverse, config.Seed);
}

public sealed class ProxyHost(RunStore store,EventPipeline pipeline):BackgroundService
{
    private readonly int _port=int.TryParse(Environment.GetEnvironmentVariable("SRSCOPE_PROXY_PORT"),out int p)?p:5001;
    private ProxyConfig _config=Load(store);
    public ProxyConfig Config {get=>Volatile.Read(ref _config);set{Volatile.Write(ref _config,value);store.SetSetting("proxy",JsonSerializer.Serialize(ProxyConfigInput.FromConfig(value)));}}
    private static ProxyConfig Load(RunStore store){try{return (JsonSerializer.Deserialize<ProxyConfigInput>(store.GetSetting("proxy")??"")??new(null,null,new(),new(),null)).ToConfig();}catch{return new(null,new(),new());}}
    protected override async Task ExecuteAsync(CancellationToken ct){if(Environment.GetEnvironmentVariable("SRSCOPE_PROXY_ENABLED")=="false")return;await using var socket=new UdpDatagramSocket(_port);var proxy=new ImpairmentProxy(socket,pipeline,Config);_ = Task.Run(async()=>{while(!ct.IsCancellationRequested){await Task.Delay(100,ct);proxy.Config=Config;}},ct);await proxy.RunAsync(ct);}
}
public sealed class DemoRunner(RunStore store,EventPipeline pipeline)
{
    public Task<(long Gbn,long Sr)> StartCompareAsync(double loss,int seed){long gbn=store.CreateRun("Go-Back-N", "GBN"),sr=store.CreateRun("Selective Repeat", "SR");_ = Task.Run(async()=>{await RunMode(gbn,ProtocolMode.GoBackN,loss,seed);await RunMode(sr,ProtocolMode.SelectiveRepeat,loss,seed);});return Task.FromResult((gbn,sr));}
    private async Task RunMode(long id,ProtocolMode mode,double loss,int seed){store.SetSetting("currentRun",id.ToString());try{await using var receiver=new UdpTransport(0,null);var target=new IPEndPoint(IPAddress.Loopback,receiver.LocalPort);await using var proxySocket=new UdpDatagramSocket(0);var proxy=new ImpairmentProxy(proxySocket,pipeline,new ProxyConfig(target,new(LossPct:loss),new(LossPct:loss),seed));using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(30));var proxyTask=proxy.RunAsync(cancel.Token);var options=new SrOptions{Mode=mode,TimeoutMs=150,IdleTimeoutMs=5000,MaxRetries=100};byte[] data=Enumerable.Range(0,40*256).Select(i=>(byte)(i*17)).ToArray();await using var sender=new UdpTransport(0,new IPEndPoint(IPAddress.Loopback,proxySocket.LocalPort));using var output=new MemoryStream();var receive=Task.Run(async()=>await new SrReceiver(receiver,options,pipeline).ReceiveAsync(output,cancel.Token));await new SrSender(sender,options,pipeline).SendAsync(new MemoryStream(data),cancel.Token);await receive;cancel.Cancel();try{await proxyTask;}catch(OperationCanceledException){}using var flushLimit=new CancellationTokenSource(TimeSpan.FromSeconds(3));while(!store.RunCompleted(id))await Task.Delay(20,flushLimit.Token);}catch(Exception ex){pipeline.Emit(new ProtocolEvent(DateTimeOffset.UtcNow,"sender",EventKind.TransferFailed,Mode:mode==ProtocolMode.GoBackN?"GBN":"SR",Note:ex.Message));}}
    public Task<long> StartAsync(string text,double loss){long run=store.CreateRun("Demo");_ = Task.Run(async()=>{try{await using var receiver=new UdpTransport(0,null);var target=new IPEndPoint(IPAddress.Loopback,receiver.LocalPort);await using var proxySocket=new UdpDatagramSocket(0);var proxyPort=proxySocket.LocalPort;var config=new ProxyConfig(target,new(LossPct:loss),new(LossPct:loss),123);var proxy=new ImpairmentProxy(proxySocket,pipeline,config);using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(9));var proxyTask=proxy.RunAsync(cancel.Token);await using var sender=new UdpTransport(0,new IPEndPoint(IPAddress.Loopback,proxyPort));var opts=new SrOptions{TimeoutMs=150,IdleTimeoutMs=5000};using var output=new MemoryStream();var receive=Task.Run(async()=>{await new SrReceiver(receiver,opts,pipeline).ReceiveAsync(output,cancel.Token);});await new SrSender(sender,opts,pipeline).SendAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)),cancel.Token);await receive;cancel.Cancel();try{await proxyTask;}catch(OperationCanceledException){}}catch(Exception ex){pipeline.Emit(new ProtocolEvent(DateTimeOffset.UtcNow,"sender",EventKind.TransferFailed,Note:ex.Message));}},CancellationToken.None);return Task.FromResult(run);}
}
