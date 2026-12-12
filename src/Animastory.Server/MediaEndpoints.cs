using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Net.Http.Headers;

internal static class MediaEndpoints
{
    private const int ChunkBytes = 768 * 1024;
    private const long MaxAssetBytes = 32L * 1024 * 1024 * 1024;
    private static readonly SemaphoreSlim[] UploadLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1)).ToArray();

    public static void Map(WebApplication app, string root, Regex projectId, Func<HttpContext, bool> authorize)
    {
        app.MapMethods("/api/projects/{id}/media/{hash}", ["HEAD", "GET", "PATCH"], async (HttpContext context, string id, string hash) =>
        {
            if (!authorize(context)) return Results.Unauthorized();
            if (!projectId.IsMatch(id) || hash.Length != 64 || hash.Any(ch => ch is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
                return Results.BadRequest();

            context.Response.Headers.CacheControl = "private, no-store";
            var file = Path.Combine(root, id, hash);
            var partial = file + ".part";
            if (HttpMethods.IsHead(context.Request.Method))
            {
                var complete = File.Exists(file);
                var info = new FileInfo(complete ? file : partial);
                SetOffset(context, info.Exists ? info.Length : 0);
                context.Response.Headers["Upload-Complete"] = complete ? "1" : "0";
                return Results.NoContent();
            }
            if (HttpMethods.IsGet(context.Request.Method))
            {
                return File.Exists(file)
                    ? Results.File(file, "application/octet-stream", entityTag: new EntityTagHeaderValue('"' + hash + '"'), enableRangeProcessing: true)
                    : Results.NotFound();
            }
            return await WriteChunkAsync(context, id, hash, file, partial);
        });
    }

    private static async Task<IResult> WriteChunkAsync(HttpContext context, string id, string hash, string file, string partial)
    {
        var request = context.Request;
        if (request.ContentType != "application/offset+octet-stream" || request.ContentLength is not long count ||
            count is < 0 or > ChunkBytes || !ReadNumber("Upload-Offset", out var offset) ||
            !ReadNumber("Upload-Length", out var length) || length is <= 0 or > MaxAssetBytes ||
            offset < 0 || offset > length - count || (count == 0 && offset != length)) return Results.BadRequest();

        bool ReadNumber(string header, out long value) => long.TryParse(request.Headers[header].ToString(), NumberStyles.None,
            CultureInfo.InvariantCulture, out value);

        var cancel = context.RequestAborted;
        var buffer = ArrayPool<byte>.Shared.Rent((int)count);
        try
        {
            await request.Body.ReadExactlyAsync(buffer.AsMemory(0, (int)count), cancel);
            var gate = UploadLocks[(StringComparer.Ordinal.GetHashCode(id + hash) & int.MaxValue) % UploadLocks.Length];
            await gate.WaitAsync(cancel);
            try
            {
                if (File.Exists(file))
                {
                    SetOffset(context, new FileInfo(file).Length);
                    context.Response.Headers["Upload-Complete"] = "1";
                    return Results.NoContent();
                }

                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await using (var stream = new FileStream(partial, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1, useAsync: true))
                {
                    SetOffset(context, stream.Length);
                    if (stream.Length != offset) return Results.Conflict();
                    stream.Position = offset;
                    await stream.WriteAsync(buffer.AsMemory(0, (int)count), cancel);
                    await stream.FlushAsync(cancel);
                    if (stream.Length < length)
                    {
                        SetOffset(context, stream.Length);
                        return Results.NoContent();
                    }
                    stream.Position = 0;
                    var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancel));
                    if (actual != hash)
                    {
                        stream.SetLength(0);
                        SetOffset(context, 0);
                        return Results.UnprocessableEntity();
                    }
                }

                File.Move(partial, file);
                SetOffset(context, length);
                context.Response.Headers["Upload-Complete"] = "1";
                return Results.NoContent();
            }
            finally { gate.Release(); }
        }
        catch (EndOfStreamException) { return Results.BadRequest(); }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void SetOffset(HttpContext context, long offset) =>
        context.Response.Headers["Upload-Offset"] = offset.ToString(CultureInfo.InvariantCulture);
}
