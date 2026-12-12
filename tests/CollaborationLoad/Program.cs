using Bit.Bcrdt;
using System.Diagnostics;
var token = Environment.GetEnvironmentVariable("ANIMASTORY_TEST_TOKEN") ?? throw new Exception("Missing token");
var origin = Environment.GetEnvironmentVariable("ANIMASTORY_TEST_ORIGIN") ?? throw new Exception("Missing origin");
if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 || !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback)) throw new ArgumentException("Use an HTTPS origin or loopback HTTP.");
const int clientCount = 10, operations = 50;
var id = "load-" + Guid.NewGuid().ToString("N");
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
var transport = new BcrdtWebSocketTransportFactory(origin.TrimEnd('/') + "/ws/{documentId}", s => s.SetRequestHeader("Authorization", "Bearer " + token));
var services = Enumerable.Range(0, clientCount).Select(_ => new BcrdtCollaborationService(new BcrdtCollaborationOptions(), transport, null)).ToArray();
try
{
    var clients = await Task.WhenAll(services.Select(s => s.OpenAsync(id, cancellationToken: timeout.Token).AsTask()));
    while (clients.Any(x => !x.IsSynced)) await Task.Delay(50, timeout.Token);
    var clock = Stopwatch.StartNew();
    var timings = new System.Collections.Concurrent.ConcurrentBag<double>();
    await Task.WhenAll(clients.Select(async (client, n) =>
    {
        for (int i = 0; i < operations; i++)
        {
            var marker = $"[{n:D2}-{i:D3}]";
            var op = Stopwatch.StartNew();
            await client.Sync!.InvokeAsync(() => { var text = client.Crdt.GetText("script"); text.Insert(text.Length, marker); }, timeout.Token);
            timings.Add(op.Elapsed.TotalMilliseconds);
            if (i % 10 == 9) await Task.Delay(25, timeout.Token);
        }
    }));
    string[] snapshots;
    do
    {
        await Task.Delay(100, timeout.Token);
        snapshots = await Task.WhenAll(clients.Select(c => c.Sync!.InvokeAsync(() => c.Crdt.GetText("script").ToString(), timeout.Token).AsTask()));
    } while (snapshots.Any(x => x.Length != clientCount * operations * 8) || snapshots.Distinct().Count() != 1);
    var expected = snapshots[0];
    foreach (var n in Enumerable.Range(0, clientCount)) foreach (var i in Enumerable.Range(0, operations))
        {
            var marker = $"[{n:D2}-{i:D3}]";
            if (expected.IndexOf(marker, StringComparison.Ordinal) != expected.LastIndexOf(marker, StringComparison.Ordinal)) throw new Exception("Duplicate marker");
            if (!expected.Contains(marker, StringComparison.Ordinal)) throw new Exception("Missing marker");
        }
    await using var freshService = new BcrdtCollaborationService(new BcrdtCollaborationOptions(), transport, null);
    var fresh = await freshService.OpenAsync(id, cancellationToken: timeout.Token);
    while (!fresh.IsSynced) await Task.Delay(100, timeout.Token);
    var recovered = await fresh.Sync!.InvokeAsync(() => fresh.Crdt.GetText("script").ToString(), timeout.Token);
    if (recovered != expected) throw new Exception("Fresh client differs");
    var ordered = timings.Order().ToArray();
    Console.WriteLine($"PASS ten clients, 500 operations, full marker set and identical text order, fresh client; elapsed {clock.Elapsed.TotalSeconds:F2}s; local invoke p50={ordered[ordered.Length / 2]:F1}ms p95={ordered[(int)(ordered.Length * 0.95)]:F1}ms; project={id}");
}
finally { foreach (var s in services) await s.DisposeAsync(); }
