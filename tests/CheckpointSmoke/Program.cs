using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Bit.Bcrdt;

using (var doc = new BcrdtDocument())
{
    var text = doc.GetText("script");
    text.Insert(0, "abcd");
    var inserted = BcrdtSnapshot.Capture(doc);
    text.Delete(1, 1);
    var deleted = BcrdtSnapshot.Capture(doc);
    Check(CheckpointCoverage.Covers(deleted, inserted), "a later deletion covers the earlier insertion");
    Check(!CheckpointCoverage.Covers(inserted, deleted), "a missing deletion cannot be acknowledged");
    text.Insert(0, "new");
    var later = BcrdtSnapshot.Capture(doc);
    Check(CheckpointCoverage.Covers(later, deleted), "a later persisted frontier covers captured changes");
    Check(!CheckpointCoverage.Covers(deleted, later), "a missing insertion cannot be acknowledged");
}

if (args.Length != 1) throw new ArgumentException("Supply the built Animastory.Server.dll path.");
var serverPath = Path.GetFullPath(args[0]);
var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
var directory = Path.Combine(Path.GetTempPath(), "animastery-checkpoint-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:5087/"), Timeout = TimeSpan.FromSeconds(3) };
var project = "checkpoint-" + Guid.NewGuid().ToString("N");
var url = $"api/session/{project}/checkpoint";
Process? server = null;

try
{
    // Refuse to use or interrupt an already running service.
    using (var probe = new TcpListener(IPAddress.Loopback, 5087)) { probe.Start(); probe.Stop(); }
    server = StartServer();
    await Ready();
    using (var denied = await http.GetAsync(url, timeout.Token))
        Check(denied.StatusCode == HttpStatusCode.Unauthorized, $"anonymous checkpoint: {denied.StatusCode}");
    using (var wrong = new HttpRequestMessage(HttpMethod.Get, url))
    {
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
        using var rejected = await http.SendAsync(wrong, timeout.Token);
        Check(rejected.StatusCode == HttpStatusCode.Unauthorized, $"invalid token: {rejected.StatusCode}");
    }
    using (var invalid = new HttpRequestMessage(HttpMethod.Get, "api/session/Invalid/checkpoint"))
    {
        invalid.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var rejected = await http.SendAsync(invalid, timeout.Token);
        Check(rejected.StatusCode == HttpStatusCode.BadRequest, $"invalid project: {rejected.StatusCode}");
    }
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    using (var session = JsonDocument.Parse(await http.GetStringAsync($"api/session/{project}", timeout.Token)))
        Check(session.RootElement.GetProperty("checkpoint").GetInt32() == 1, "checkpoint capability missing");

    var transport = new BcrdtWebSocketTransportFactory("http://127.0.0.1:5087/ws/{documentId}",
        socket => socket.SetRequestHeader("Authorization", "Bearer " + token));
    byte[] deleted;
    string expected;
    await using (var service = new BcrdtCollaborationService(new BcrdtCollaborationOptions(), transport, null))
    await using (var peerService = new BcrdtCollaborationService(new BcrdtCollaborationOptions(), transport, null))
    {
        var shared = await service.OpenAsync(project, cancellationToken: timeout.Token);
        var peer = await peerService.OpenAsync(project, cancellationToken: timeout.Token);
        while (!shared.IsSynced || !peer.IsSynced) await Task.Delay(25, timeout.Token);
        var sync = shared.Sync!;
        var peerSync = peer.Sync!;
        await Task.WhenAll(
            sync.InvokeAsync(() => shared.Crdt.GetText("script").Insert(0, "A😀B"), timeout.Token).AsTask(),
            peerSync.InvokeAsync(() => peer.Crdt.GetText("script").Insert(0, "第二"), timeout.Token).AsTask());
        var frontier = await sync.InvokeAsync(() => shared.Crdt.GetText("script").ToString(), timeout.Token);
        while (!frontier.Contains("A😀B", StringComparison.Ordinal) || !frontier.Contains("第二", StringComparison.Ordinal))
        {
            await Task.Delay(25, timeout.Token);
            frontier = await sync.InvokeAsync(() => shared.Crdt.GetText("script").ToString(), timeout.Token);
        }
        var inserted = await sync.InvokeAsync(() => BcrdtSnapshot.Capture(shared.Crdt).Encode(), timeout.Token);
        await ExpectCheckpoint(inserted);
        await sync.InvokeAsync(() => shared.Crdt.GetText("script").Delete(frontier.IndexOf("😀", StringComparison.Ordinal), 2), timeout.Token);
        deleted = await sync.InvokeAsync(() => BcrdtSnapshot.Capture(shared.Crdt).Encode(), timeout.Token);
        Check(!inserted.SequenceEqual(deleted), "deletion must change the checkpoint");
        await ExpectCheckpoint(deleted);
        expected = frontier.Replace("😀", "", StringComparison.Ordinal);
        while (await peerSync.InvokeAsync(() => peer.Crdt.GetText("script").ToString(), timeout.Token) != expected)
            await Task.Delay(25, timeout.Token);
    }

    server.Kill(entireProcessTree: true);
    await server.WaitForExitAsync(timeout.Token);
    server.Dispose();
    server = StartServer();
    await Ready();
    await ExpectCheckpoint(deleted);
    await using (var freshService = new BcrdtCollaborationService(new BcrdtCollaborationOptions(), transport, null))
    {
        var fresh = await freshService.OpenAsync(project, cancellationToken: timeout.Token);
        while (!fresh.IsSynced) await Task.Delay(25, timeout.Token);
        var actual = await fresh.Sync!.InvokeAsync(() => fresh.Crdt.GetText("script").ToString(), timeout.Token);
        Check(actual == expected, "fresh client must recover the deleted text after restart");
    }
    Console.WriteLine("Verified authentication, capability, two simultaneous writers, deletion snapshots, no-store, and persistence across abrupt restart.");
}
finally
{
    if (server is not null)
    {
        if (!server.HasExited) { server.Kill(entireProcessTree: true); await server.WaitForExitAsync(); }
        server.Dispose();
    }
}

Process StartServer()
{
    var info = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true };
    info.ArgumentList.Add(serverPath);
    info.Environment["ANIMASTORY_TOKEN"] = token;
    info.Environment["ANIMASTORY_DATA"] = directory;
    return Process.Start(info) ?? throw new InvalidOperationException("Server did not start.");
}

async Task Ready()
{
    while (true)
    {
        timeout.Token.ThrowIfCancellationRequested();
        if (server!.HasExited) throw new InvalidOperationException("Server exited during startup.");
        try { using var response = await http.GetAsync("health", timeout.Token); if (response.IsSuccessStatusCode) return; }
        catch (HttpRequestException) { }
        await Task.Delay(50, timeout.Token);
    }
}

async Task ExpectCheckpoint(byte[] expected)
{
    while (true)
    {
        using var response = await http.GetAsync(url, timeout.Token);
        Check(response.IsSuccessStatusCode, $"checkpoint response: {response.StatusCode}");
        Check(response.Headers.CacheControl?.NoStore == true, "checkpoint response must not be cached");
        Check(response.Content.Headers.ContentType?.MediaType == "application/octet-stream", "checkpoint content type");
        var actual = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        if (CheckpointCoverage.Covers(BcrdtSnapshot.Decode(actual), BcrdtSnapshot.Decode(expected))) return;
        await Task.Delay(25, timeout.Token);
    }
}

static void Check(bool success, string label)
{
    if (!success) throw new InvalidOperationException(label);
}
