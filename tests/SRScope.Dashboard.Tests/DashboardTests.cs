using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using SRScope.Protocol;

namespace SRScope.Dashboard.Tests;

[CollectionDefinition("Dashboard", DisableParallelization = true)]
public sealed class DashboardCollection { }

[Collection("Dashboard")]
public sealed class DashboardTests : IAsyncLifetime
{
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"srscope-{Guid.NewGuid():N}.db");
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("SRSCOPE_DB", _db);
        Environment.SetEnvironmentVariable("SRSCOPE_PROXY_ENABLED", "false");
        Environment.SetEnvironmentVariable("SRSCOPE_TOKEN", null);
        _factory = new WebApplicationFactory<Program>();
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(_db)!, Path.GetFileName(_db) + "*")) File.Delete(file);
    }

    [Fact]
    public async Task StaticDashboard_HasJavascriptContentTypeAndCsp()
    {
        using HttpResponseMessage home = await _client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Contains("<title>SRScope", await home.Content.ReadAsStringAsync());
        Assert.Contains("default-src 'self'; connect-src 'self' ws: wss:; img-src 'self' data:", home.Headers.GetValues("Content-Security-Policy"));
        using HttpResponseMessage script = await _client.GetAsync("/js/state.js");
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Contains("javascript", script.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Ingest_ThreeEvents_HistoryHasOrderedIdsAndPaging()
    {
        ProtocolEvent[] events = Enumerable.Range(0, 3).Select(i => new ProtocolEvent(DateTimeOffset.UnixEpoch.AddSeconds(i), "sender", EventKind.PacketSent, i)).ToArray();
        Assert.Equal(HttpStatusCode.Accepted, (await _client.PostAsJsonAsync("/api/events", events)).StatusCode);
        JsonElement[] rows = await ReadEventsAsync();
        Assert.Equal(3, rows.Length);
        Assert.True(rows[0].GetProperty("id").GetInt64() < rows[1].GetProperty("id").GetInt64());
        long first = rows[0].GetProperty("id").GetInt64();
        JsonElement[] page = await _client.GetFromJsonAsync<JsonElement[]>($"/api/runs/{rows[0].GetProperty("runId").GetInt64()}/events?after={first}&limit=1") ?? [];
        Assert.Single(page);
        Assert.Equal(rows[1].GetProperty("id").GetInt64(), page[0].GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task PostEvent_SignalRClientReceivesBroadcast()
    {
        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        HubConnection hub = new HubConnectionBuilder().WithUrl(new Uri(_client.BaseAddress!, "/hub"), o => { o.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler(); o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling; }).Build();
        hub.On<JsonElement>("event", received.SetResult);
        await hub.StartAsync();
        try
        {
            await _client.PostAsJsonAsync("/api/events", new[] { new ProtocolEvent(DateTimeOffset.UtcNow, "sender", EventKind.PacketSent, 7) });
            Assert.Equal(7, (await received.Task.WaitAsync(TimeSpan.FromSeconds(1))).GetProperty("seq").GetInt32());
        }
        finally { await hub.DisposeAsync(); }
    }

    [Fact]
    public async Task InvalidNode_AndOversizedEventList_AreRejected()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/events", new[] { new ProtocolEvent(DateTimeOffset.UtcNow, "other", EventKind.PacketSent) })).StatusCode);
        ProtocolEvent[] many = Enumerable.Repeat(new ProtocolEvent(DateTimeOffset.UtcNow, "sender", EventKind.PacketSent), 501).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/events", many)).StatusCode);
        using var large = new StringContent("[\"" + new string('a', 300_000) + "\"]", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await _client.PostAsync("/api/events", large)).StatusCode);
    }

    [Fact]
    public async Task ProxyConfig_PutAndGet_PersistsIpv4Endpoint()
    {
        var config = new
        {
            targetHost = "127.0.0.1",
            targetPort = 5000,
            forward = new { lossPct = 20 },
            reverse = new { lossPct = 20 },
            seed = 123
        };

        using HttpResponseMessage update = await _client.PutAsJsonAsync("/api/proxy", config);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        JsonElement restored = await _client.GetFromJsonAsync<JsonElement>("/api/proxy");
        Assert.Equal("127.0.0.1", restored.GetProperty("targetHost").GetString());
        Assert.Equal(5000, restored.GetProperty("targetPort").GetInt32());
        Assert.Equal(20, restored.GetProperty("forward").GetProperty("lossPct").GetDouble());
        Assert.Equal(123, restored.GetProperty("seed").GetInt32());
    }

    [Fact]
    public async Task TokenSet_PostRequiresCorrectToken_GetRemainsOpen()
    {
        Environment.SetEnvironmentVariable("SRSCOPE_TOKEN", "correct");
        try
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.PostAsJsonAsync("/api/events", Array.Empty<ProtocolEvent>())).StatusCode);
            using var wrong = new HttpRequestMessage(HttpMethod.Post, "/api/events") { Content = JsonContent.Create(Array.Empty<ProtocolEvent>()) };
            wrong.Headers.Add("X-Token", "wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(wrong)).StatusCode);
            using var right = new HttpRequestMessage(HttpMethod.Post, "/api/events") { Content = JsonContent.Create(Array.Empty<ProtocolEvent>()) };
            right.Headers.Add("X-Token", "correct");
            Assert.Equal(HttpStatusCode.Accepted, (await _client.SendAsync(right)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/runs")).StatusCode);
        }
        finally { Environment.SetEnvironmentVariable("SRSCOPE_TOKEN", null); }
    }

    [Fact]
    public async Task NewRun_StampsLaterEventsAndKeepsFiftyRuns()
    {
        using HttpResponseMessage firstResponse = await _client.PostAsJsonAsync("/api/runs", new { name = "first" });
        JsonElement first = await firstResponse.Content.ReadFromJsonAsync<JsonElement>();
        long firstId = first.GetProperty("id").GetInt64();
        await _client.PostAsJsonAsync("/api/events", new[] { new ProtocolEvent(DateTimeOffset.UtcNow, "receiver", EventKind.PacketReceived) });
        using HttpResponseMessage secondResponse = await _client.PostAsJsonAsync("/api/runs", new { name = "second" });
        JsonElement second = await secondResponse.Content.ReadFromJsonAsync<JsonElement>();
        long secondId = second.GetProperty("id").GetInt64();
        await _client.PostAsJsonAsync("/api/events", new[] { new ProtocolEvent(DateTimeOffset.UtcNow, "sender", EventKind.TransferCompleted) });
        JsonElement[] newRunEvents = await WaitForEventsAsync(secondId, 2);
        Assert.Equal(2, newRunEvents.Length);
        Assert.All(newRunEvents, e => Assert.Equal(secondId, e.GetProperty("runId").GetInt64()));
        for (int i = 0; i < 50; i++) await _client.PostAsJsonAsync("/api/runs", new { name = $"run-{i}" });
        Assert.Equal(50, (await _client.GetFromJsonAsync<JsonElement[]>("/api/runs"))!.Length);
        Assert.DoesNotContain((await _client.GetFromJsonAsync<JsonElement[]>("/api/runs"))!, r => r.GetProperty("id").GetInt64() == firstId);
    }

    [Fact]
    public async Task HttpEventSink_DeliversOneThousandEvents()
    {
        await using (var sink = new HttpEventSink(_client.BaseAddress!, null, _factory.Server.CreateHandler()))
            for (int i = 0; i < 1000; i++) sink.Emit(new ProtocolEvent(DateTimeOffset.UtcNow, "sender", EventKind.PacketSent, i));
        long runId = 0;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!deadline.IsCancellationRequested)
        {
            JsonElement[] runs = await _client.GetFromJsonAsync<JsonElement[]>("/api/runs", deadline.Token) ?? [];
            if (runs.Length > 0) { runId = runs[0].GetProperty("id").GetInt64(); break; }
            await Task.Delay(20, deadline.Token);
        }
        Assert.NotEqual(0, runId);
        Assert.Equal(1000, (await WaitForEventsAsync(runId, 1000, TimeSpan.FromSeconds(5))).Length);
    }

    [Fact]
    public async Task HttpEventSink_ServerDown_EmitDoesNotBlock()
    {
        await using var sink = new HttpEventSink(new Uri("http://127.0.0.1:1"), null);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++) sink.Emit(new ProtocolEvent(DateTimeOffset.UtcNow, "sender", EventKind.PacketSent, i));
        Assert.True(timer.Elapsed < TimeSpan.FromMilliseconds(200));
    }

    [Fact]
    public async Task DemoWithTwentyPercentLoss_CompletesBothNodes()
    {
        Assert.Equal(HttpStatusCode.Accepted, (await _client.PostAsJsonAsync("/api/demo", new { text = "demo", lossPct = 20 })).StatusCode);
        long runId = (await _client.GetFromJsonAsync<JsonElement[]>("/api/runs"))![0].GetProperty("id").GetInt64();
        JsonElement[] rows = await WaitForEventsAsync(runId, 1, TimeSpan.FromSeconds(10));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!limit.IsCancellationRequested)
        {
            rows = await ReadRunEventsAsync(runId);
            if (rows.Any(e => e.GetProperty("kind").GetString() == "TransferCompleted" && e.GetProperty("node").GetString() == "sender") && rows.Any(e => e.GetProperty("kind").GetString() == "TransferCompleted" && e.GetProperty("node").GetString() == "receiver")) return;
            await Task.Delay(50, limit.Token);
        }
        Assert.Fail("Demo did not complete at both protocol endpoints.");
    }

    [Fact]
    public async Task SummaryAndCompare_UseStoredEventCountsAndHandCalculatedSavings()
    {
        long gbn = await CreateRunAsync("GBN", "GBN");
        var start = new ProtocolEvent(DateTimeOffset.UnixEpoch.AddMilliseconds(100), "sender", EventKind.TransferStarted, Mode: "GBN");
        ProtocolEvent[] gbnEvents = [start,
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(110), "sender", EventKind.PacketSent, 0, Length: 4),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(120), "sender", EventKind.PacketRetransmitted, 0),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(130), "sender", EventKind.AckReceived, 0),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(140), "proxy", EventKind.ProxyDropped),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(150), "proxy", EventKind.ProxyCorrupted),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(180), "sender", EventKind.TransferCompleted),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(170), "receiver", EventKind.PacketDelivered, 0, Length: 4)];
        await PostEventsAsync(gbn, gbnEvents);
        long sr = await CreateRunAsync("SR", "SR");
        await PostEventsAsync(sr, [start with { Mode = "SR" },
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(120), "sender", EventKind.PacketSent, 0),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(130), "sender", EventKind.AckReceived, 0),
            new(DateTimeOffset.UnixEpoch.AddMilliseconds(180), "sender", EventKind.TransferCompleted)]);

        JsonElement summary = await _client.GetFromJsonAsync<JsonElement>($"/api/runs/{gbn}/summary");
        Assert.Equal("GBN", summary.GetProperty("mode").GetString());
        Assert.Equal(1, summary.GetProperty("dataSent").GetInt64());
        Assert.Equal(1, summary.GetProperty("retransmissions").GetInt64());
        Assert.Equal(1, summary.GetProperty("acksReceived").GetInt64());
        Assert.Equal(1, summary.GetProperty("dropped").GetInt64());
        Assert.Equal(1, summary.GetProperty("corrupted").GetInt64());
        Assert.Equal(80, summary.GetProperty("durationMs").GetInt64());
        Assert.Equal(4, summary.GetProperty("bytes").GetInt64());
        JsonElement comparison = await _client.GetFromJsonAsync<JsonElement>($"/api/compare?a={gbn}&b={sr}");
        Assert.Equal(100, comparison.GetProperty("retxSavedPct").GetDouble());
    }

    [Fact]
    public async Task DemoCompare_ReturnsTwoCompletedRuns()
    {
        using HttpResponseMessage response = await _client.PostAsJsonAsync("/api/demo/compare", new { lossPct = 20, seed = 17 });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        JsonElement ids = await response.Content.ReadFromJsonAsync<JsonElement>();
        long gbn = ids.GetProperty("gbn").GetInt64(), sr = ids.GetProperty("sr").GetInt64();
        Assert.NotEqual(gbn, sr);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!deadline.IsCancellationRequested)
        {
            if (await CompletedAsync(gbn) && await CompletedAsync(sr)) return;
            await Task.Delay(50, deadline.Token);
        }
        Assert.Fail("Comparison runs did not complete.");
    }

    private async Task<long> CreateRunAsync(string name, string mode)
    {
        using HttpResponseMessage response = await _client.PostAsJsonAsync("/api/runs", new { name, mode });
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    private async Task PostEventsAsync(long runId, ProtocolEvent[] events)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await _client.PostAsJsonAsync("/api/events", events)).StatusCode);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!deadline.IsCancellationRequested)
        {
            if ((await ReadRunEventsAsync(runId)).Length >= events.Length) return;
            await Task.Delay(20, deadline.Token);
        }
        Assert.Fail("Seeded events were not persisted.");
    }

    private async Task<bool> CompletedAsync(long runId)
    {
        JsonElement[] rows = await ReadRunEventsAsync(runId);
        return rows.Any(e => e.GetProperty("kind").GetString() == "TransferCompleted" && e.GetProperty("node").GetString() == "sender") &&
            rows.Any(e => e.GetProperty("kind").GetString() == "TransferCompleted" && e.GetProperty("node").GetString() == "receiver");
    }

    private async Task<JsonElement[]> ReadEventsAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!deadline.IsCancellationRequested)
        {
            JsonElement[]? runs = await _client.GetFromJsonAsync<JsonElement[]>("/api/runs", deadline.Token);
            if (runs is { Length: > 0 })
            {
                long id = runs[0].GetProperty("id").GetInt64();
                JsonElement[]? rows = await _client.GetFromJsonAsync<JsonElement[]>($"/api/runs/{id}/events", deadline.Token);
                if (rows is { Length: > 0 }) return rows;
            }
            await Task.Delay(20, deadline.Token);
        }
        return [];
    }

    private async Task<JsonElement[]> WaitForEventsAsync(long runId, int count = 1, TimeSpan? timeout = null)
    {
        using var deadline = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(2));
        while (!deadline.IsCancellationRequested)
        {
            JsonElement[] rows = await ReadRunEventsAsync(runId);
            if (rows.Length >= count) return rows;
            await Task.Delay(20, deadline.Token);
        }
        return [];
    }

    private async Task<JsonElement[]> ReadRunEventsAsync(long runId) => await _client.GetFromJsonAsync<JsonElement[]>($"/api/runs/{runId}/events?limit=2000") ?? [];
}
