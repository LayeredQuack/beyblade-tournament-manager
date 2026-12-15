using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Models;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;
using BeybladeTournamentServer.TournamentLogic;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// ========== Services ==========
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<TournamentFormatPlanner>();
builder.Services.AddSingleton<SwissPairingEngine>();
builder.Services.AddSingleton<SingleEliminationBracketEngine>();
builder.Services.AddSingleton<TournamentStoreService>();

// CORS (needed while developing or if you ever host Angular separately)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngularClient", policy =>
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader());
});

var app = builder.Build();

// ========== Initialize Database ==========
var dbInitializer = app.Services.GetRequiredService<DatabaseInitializer>();
await dbInitializer.InitializeAsync(app.Lifetime.ApplicationStopping);

// ========== Middleware ==========
app.UseCors("AllowAngularClient");
app.UseWebSockets();

// ========== WebSocket endpoint ==========
// WebSocket endpoint for the Angular client
app.Map("/ws", async context =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
    app.Logger.LogInformation("Angular client connected via WebSocket");

    var storeService = context.RequestServices.GetRequiredService<TournamentStoreService>();
    var buffer = new byte[1024 * 4];

    while (webSocket.State == WebSocketState.Open)
    {
        var result = await webSocket.ReceiveAsync(
            new ArraySegment<byte>(buffer), context.RequestAborted);

        if (result.MessageType == WebSocketMessageType.Close)
        {
            await webSocket.CloseAsync(
                WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
            app.Logger.LogInformation("Angular client disconnected");
            break;
        }

        // Handle text messages
        if (result.MessageType == WebSocketMessageType.Text)
        {
            string message = Encoding.UTF8.GetString(buffer, 0, result.Count);
            app.Logger.LogInformation("Received from Angular: {Message}", message);

            string response = await HandleTextMessageAsync(
                message,
                storeService,
                app.Logger,
                context.RequestAborted);

            await webSocket.SendAsync(
                new ArraySegment<byte>(Encoding.UTF8.GetBytes(response)),
                WebSocketMessageType.Text,
                endOfMessage: true,
                CancellationToken.None);
        }

        // Handle binary messages (just log and ignore)
        if (result.MessageType == WebSocketMessageType.Binary)
        {
            app.Logger.LogInformation("Received binary message of length: {Length}", result.Count);
        }
    }
});

// ========== Serve Angular static files ==========
string angularBuildPath = builder.Configuration["Angular:BuildPath"]
    ?? "../www/browser";

string staticRootPath = Path.GetFullPath(
    Path.Combine(Directory.GetCurrentDirectory(), angularBuildPath));

app.Logger.LogInformation("Serving Angular from: {Path}", staticRootPath);

if (!Directory.Exists(staticRootPath))
{
    app.Logger.LogWarning("Angular build folder not found: {Path}", staticRootPath);
    Directory.CreateDirectory(staticRootPath);
}

var fileProvider = new PhysicalFileProvider(staticRootPath);

// Serve index.html automatically for "/"
app.UseDefaultFiles(new DefaultFilesOptions
{
    FileProvider = fileProvider,
    RequestPath = ""
});

// Serve all static assets (JS, CSS, images, etc.)
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = fileProvider,
    RequestPath = ""
});

// SPA fallback – any unknown route returns index.html so Angular routing works
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    FileProvider = fileProvider
});

// ========== Start server on configured port ==========
int port = builder.Configuration.GetValue<int>("Port", 5000);
app.Urls.Add($"http://0.0.0.0:{port}");   // listen on all interfaces

app.Run();

static async Task<string> HandleTextMessageAsync(
    string message,
    TournamentStoreService storeService,
    ILogger logger,
    CancellationToken cancellationToken)
{
    try
    {
        var envelope = JsonSerializer.Deserialize<SocketEnvelope>(message);

        if (string.Equals(envelope?.Type, SocketMessageTypes.GetActiveTournaments, StringComparison.OrdinalIgnoreCase))
        {
            var tournaments = await storeService.GetActiveTournamentsAsync(cancellationToken);
            return JsonSerializer.Serialize(new
            {
                type = SocketMessageTypes.ActiveTournamentsLoaded,
                tournaments
            });
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.StartTournament, StringComparison.OrdinalIgnoreCase))
        {
            var startRequest = JsonSerializer.Deserialize<StartTournamentMessage>(message);
            if (startRequest is null)
            {
                return JsonSerializer.Serialize(new
                {
                    type = SocketMessageTypes.Error,
                    message = "Invalid start-tournament payload."
                });
            }

            var created = await storeService.CreateTournamentAsync(startRequest, cancellationToken);

            return JsonSerializer.Serialize(new
            {
                type = SocketMessageTypes.TournamentCreated,
                tournamentId = created.TournamentId,
                tournamentName = created.TournamentName,
                swissRounds = created.SwissRounds,
                topCutSize = created.TopCutSize,
                playerCount = created.PlayerCount
            });
        }
    }
    catch (ArgumentException ex)
    {
        logger.LogWarning(ex, "Validation error handling WebSocket message");
        return JsonSerializer.Serialize(new
        {
            type = SocketMessageTypes.Error,
            message = ex.Message
        });
    }
    catch (JsonException ex)
    {
        logger.LogWarning(ex, "JSON parse error on WebSocket message");
        return $"server: {message}";
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error handling WebSocket message");
        return JsonSerializer.Serialize(new
        {
            type = SocketMessageTypes.Error,
            message = "Failed to process tournament request."
        });
    }

    return $"server: {message}";
}