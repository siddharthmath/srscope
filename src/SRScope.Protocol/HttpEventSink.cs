using System.Net.Http.Json;
using System.Threading.Channels;

namespace SRScope.Protocol;

public sealed class HttpEventSink : IEventSink, IAsyncDisposable
{
    private readonly HttpClient _client;
    private readonly Channel<ProtocolEvent> _channel = Channel.CreateBounded<ProtocolEvent>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = false });
    private readonly Task _worker;
    private int _warned;
    public HttpEventSink(Uri dashboard, string? token) : this(dashboard, token, null) { }
    public HttpEventSink(Uri dashboard, string? token, HttpMessageHandler? handler)
    {
        _client = handler is null ? new HttpClient() : new HttpClient(handler);
        _client.BaseAddress = dashboard;
        if (token is not null) _client.DefaultRequestHeaders.Add("X-Token", token);
        _worker = RunAsync();
    }
    public void Emit(ProtocolEvent e) { try { _channel.Writer.TryWrite(e); } catch { } }
    private async Task RunAsync()
    {
        List<ProtocolEvent> batch = new(100);
        try
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                batch.Clear();
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
                while (batch.Count < 100)
                {
                    while (batch.Count < 100 && _channel.Reader.TryRead(out ProtocolEvent? item)) batch.Add(item);
                    if (batch.Count == 100) break;
                    try { if (!await _channel.Reader.WaitToReadAsync(timeout.Token).ConfigureAwait(false)) break; }
                    catch (OperationCanceledException) { break; }
                }
                if (batch.Count == 0) continue;
                try { using HttpResponseMessage response = await _client.PostAsJsonAsync("/api/events", batch).ConfigureAwait(false); response.EnsureSuccessStatusCode(); }
                catch (Exception ex)
                { if (Interlocked.Exchange(ref _warned, 1) == 0) Console.Error.WriteLine($"warning: dashboard event delivery failed: {ex.Message}"); }
            }
        }
        catch (OperationCanceledException) { }
    }
    public async ValueTask DisposeAsync()
    {
        _channel.Writer.TryComplete();
        try { await _worker.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch (TimeoutException) { }
        _client.Dispose();
    }
}
