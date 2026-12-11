using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Bit.Bcrdt;

var builder = WebApplication.CreateBuilder(args);
var token = builder.Configuration["ANIMASTORY_TOKEN"];
if (string.IsNullOrWhiteSpace(token) || token.Length < 32)
    throw new InvalidOperationException("Set ANIMASTORY_TOKEN to a random secret of at least 32 characters.");

var expectedToken = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + token));
var dataDirectory = Path.GetFullPath(builder.Configuration["ANIMASTORY_DATA"] ?? "data");
Directory.CreateDirectory(dataDirectory);
builder.Services.AddBitBcrdtRelayConnections();
builder.Services.AddBitBcrdtDocumentHost(_ => new BcrdtDocumentHostOptions
{
    Store = new BcrdtFileSystemDocumentStore(dataDirectory)
});

var app = builder.Build();
var projectId = new Regex("\\A[a-z0-9][a-z0-9-]{0,62}\\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
bool IsAuthorized(HttpContext context) => CryptographicOperations.FixedTimeEquals(
    SHA256.HashData(Encoding.UTF8.GetBytes(context.Request.Headers.Authorization.ToString())),
    expectedToken);

app.UseWebSockets();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/ws"))
    {
        if (!IsAuthorized(context))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (context.GetRouteValue("documentId") is not string id || !projectId.IsMatch(id))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
    }
    await next(context);
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGet("/api/session/{documentId}", (HttpContext context, string documentId) =>
{
    if (!IsAuthorized(context)) return Results.Unauthorized();
    return projectId.IsMatch(documentId)
        ? Results.Ok(new { project = documentId, media = 1 })
        : Results.BadRequest();
});
MediaEndpoints.Map(app, Path.Combine(dataDirectory, "media"), projectId, IsAuthorized);
app.MapBitBcrdtWebSocket("/ws/{documentId}", authorize: (_, _) => ValueTask.FromResult(true),
    options: new BcrdtWebSocketEndpointOptions { DocumentHost = app.Services.GetRequiredService<BcrdtDocumentHost>() });
app.Run("http://127.0.0.1:5087");
