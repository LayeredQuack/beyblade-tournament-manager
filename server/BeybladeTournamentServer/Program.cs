using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using BeybladeStream.Contracts;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Integration;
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
builder.Services.AddSingleton<TournamentDbAccess>();
builder.Services.AddSingleton<TournamentQueryService>();
builder.Services.AddSingleton<TournamentLifecycleService>();
builder.Services.AddSingleton<MatchResultService>();
builder.Services.AddSingleton<MatchBeybladesService>();
builder.Services.AddSingleton<RoundProgressionService>();
builder.Services.AddSingleton<TournamentEditService>();
builder.Services.AddSingleton<TournamentStoreService>();
builder.Services.AddSingleton<PlayerDirectoryService>();
builder.Services.AddSingleton<ProfilePictureStorage>();
builder.Services.AddSingleton<WebSocketConnectionManager>();
builder.Services.AddSingleton<RestTargetSettingsService>();
builder.Services.AddSingleton<TournamentRestOutboxService>();
builder.Services.AddHttpClient("TournamentManagerRest", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHostedService<RestNotificationDispatcher>();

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

// Rebuild any missing REST notifications from persisted REST-linked tournament state.
var startupQueryService = app.Services.GetRequiredService<TournamentQueryService>();
var startupOutbox = app.Services.GetRequiredService<TournamentRestOutboxService>();
foreach (var restTournament in await startupQueryService.GetRestLinkedTournamentsAsync(app.Lifetime.ApplicationStopping))
{
    await startupOutbox.QueueSnapshotAsync(restTournament, app.Lifetime.ApplicationStopping);
}

// ========== Middleware ==========
app.UseCors("AllowAngularClient");
app.UseWebSockets(new WebSocketOptions
{
    // Notice laptops and phones that vanished without closing their socket.
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(20)
});

// Profile pictures are uploaded over HTTP (multipart), not /ws.
var uploadsRoot = Path.Combine(app.Environment.ContentRootPath, "uploads");
Directory.CreateDirectory(Path.Combine(uploadsRoot, "profiles"));
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsRoot),
    RequestPath = "/uploads"
});

app.MapPost("/api/uploads/profile-picture", async (
    HttpRequest request,
    ProfilePictureStorage storage,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken) =>
{
    var logger = loggerFactory.CreateLogger("ProfilePictureUpload");
    if (!request.HasFormContentType)
    {
        return Results.BadRequest(new
        {
            message = "Send the image as multipart/form-data with field 'file'."
        });
    }

    IFormCollection form;
    try
    {
        form = await request.ReadFormAsync(cancellationToken);
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Failed to read profile-picture form");
        return Results.BadRequest(new { message = "Could not read the uploaded file." });
    }

    var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
    if (file is null)
    {
        return Results.BadRequest(new { message = "Choose an image file named 'file'." });
    }

    try
    {
        var result = await storage.SaveAsync(file, cancellationToken);
        logger.LogInformation(
            "Stored profile picture {Url} ({Size} bytes)",
            result.Url,
            result.SizeBytes);
        return Results.Ok(result);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
}).DisableAntiforgery();

// Read-back endpoint referenced by the 201 response from CreateTournament.
app.MapGet("/api/tournaments/{tournamentId:long}", async (
    long tournamentId,
    TournamentQueryService queryService,
    CancellationToken cancellationToken) =>
{
    if (tournamentId <= 0)
        return Results.BadRequest(new { message = "Tournament ID must be a positive integer." });

    var snapshot = await queryService.GetTournamentAsync(tournamentId, cancellationToken);
    return snapshot is null ? Results.NotFound() : Results.Ok(snapshot);
});

// QuackStudio -> Tournament Manager: create a direct single-elimination tournament.
app.MapPost("/CreateTournament", async (
    CreateTournamentRequest request,
    TournamentLifecycleService lifecycle,
    TournamentQueryService queryService,
    TournamentRestOutboxService restOutbox,
    WebSocketConnectionManager connections,
    CancellationToken cancellationToken) =>
{
    try
    {
        if (string.IsNullOrWhiteSpace(request.ExternalTournamentId))
            return Results.BadRequest(new { message = "externalTournamentId is required." });

        var existingId = await lifecycle.FindByExternalTournamentIdAsync(
            request.ExternalTournamentId.Trim(), cancellationToken);
        if (existingId.HasValue)
        {
            var existingSnapshot = await queryService.GetTournamentAsync(existingId.Value, cancellationToken);
            if (existingSnapshot is null)
                return Results.Conflict(new { message = "The external tournament ID is already associated with a missing tournament." });

            // An idempotent retry also repairs any notifications that were not
            // queued before a previous process interruption.
            await restOutbox.QueueSnapshotAsync(existingSnapshot, cancellationToken);

            return Results.Ok(new CreateTournamentResponse(
                request.ExternalTournamentId.Trim(),
                existingSnapshot.Tournament.Id,
                existingSnapshot.Tournament.Name,
                existingSnapshot.Tournament.PlayerCount,
                existingSnapshot.Tournament.ShouldPostRestUpdates,
                AlreadyExists: true));
        }

        var created = await lifecycle.CreateTournamentFromRestAsync(request, cancellationToken);
        var snapshot = await queryService.GetTournamentAsync(created.TournamentId, cancellationToken);
        if (snapshot is null)
            return Results.Problem("Tournament was created but its state could not be loaded.");

        await restOutbox.QueueSnapshotAsync(snapshot, cancellationToken);

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var broadcast = SerializeEnvelope(
            SocketMessageTypes.TournamentChanged,
            new TournamentChangedEventPayload(TournamentChangeTypeValues.TournamentCreated, snapshot),
            options);
        await connections.BroadcastAsync(broadcast, cancellationToken: cancellationToken);

        return Results.Created(
            $"/api/tournaments/{created.TournamentId}",
            new CreateTournamentResponse(
                request.ExternalTournamentId.Trim(),
                created.TournamentId,
                created.TournamentName,
                created.PlayerCount,
                ShouldPostRestUpdates: true,
                AlreadyExists: false));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { message = ex.Message });
    }
});

// ========== WebSocket endpoint ==========
// Requests are handled one at a time across all connections, including their
// broadcast. Otherwise two operators saving together could have an older
// snapshot delivered after a newer one, leaving screens on stale pairings.
var requestGate = new SemaphoreSlim(1, 1);
const int MaxMessageBytes = 1024 * 1024;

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
    var playerDirectory = context.RequestServices.GetRequiredService<PlayerDirectoryService>();
    var connections = context.RequestServices.GetRequiredService<WebSocketConnectionManager>();
    var restTargetSettings = context.RequestServices.GetRequiredService<RestTargetSettingsService>();
    var restOutbox = context.RequestServices.GetRequiredService<TournamentRestOutboxService>();
    var connectionId = connections.Register(webSocket);
    var version = ReadServerVersion();
    var versionOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    var versionMessage = SerializeEnvelope(
        SocketMessageTypes.ServerVersion,
        new ServerVersionResponsePayload(version),
        versionOptions);
    await connections.SendAsync(connectionId, versionMessage, context.RequestAborted);

    // Publish the effective REST destination. This comes from appsettings.json
    // unless the browser has a saved per-user override to apply afterward.
    var configuredRestTarget = restTargetSettings.Current;
    var restTargetMessage = SerializeEnvelope(
        SocketMessageTypes.RestTargetUpdated,
        new RestTargetUpdatedResponsePayload(configuredRestTarget.Ip, configuredRestTarget.Port),
        versionOptions);
    await connections.SendAsync(connectionId, restTargetMessage, context.RequestAborted);

    // Stop listening when the server shuts down; otherwise it waits for every open browser.
    using var listening = CancellationTokenSource.CreateLinkedTokenSource(
        context.RequestAborted, app.Lifetime.ApplicationStopping);
    var buffer = new byte[1024 * 16];
    using var incoming = new MemoryStream();

    try
    {
      while (webSocket.State == WebSocketState.Open && !listening.IsCancellationRequested)
      {
        var result = await webSocket.ReceiveAsync(
            new ArraySegment<byte>(buffer), listening.Token);

        if (result.MessageType == WebSocketMessageType.Close)
        {
            await webSocket.CloseAsync(
                WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
            app.Logger.LogInformation("Angular client disconnected");
            break;
        }

        // One message can span several frames; collect all of them before parsing.
        incoming.Write(buffer, 0, result.Count);
        if (incoming.Length > MaxMessageBytes)
        {
            await webSocket.CloseAsync(
                WebSocketCloseStatus.MessageTooBig, "Message too large", CancellationToken.None);
            break;
        }

        if (!result.EndOfMessage)
        {
            continue;
        }

        if (result.MessageType == WebSocketMessageType.Text)
        {
            string message = Encoding.UTF8.GetString(incoming.GetBuffer(), 0, (int)incoming.Length);
            incoming.SetLength(0);
            app.Logger.LogInformation("Received from Angular: {Message}", message);

            await requestGate.WaitAsync(listening.Token);
            try
            {
                // Once received, a request runs to completion even if this browser
                // disconnects, so the result is saved and every other screen hears about it.
                string response = await HandleTextMessageAsync(
                    message,
                    storeService,
                    playerDirectory,
                    connections,
                    restTargetSettings,
                    restOutbox,
                    connectionId,
                    app.Logger,
                    app.Lifetime.ApplicationStopping,
                    app.Lifetime.ApplicationStopping);

                await connections.SendAsync(connectionId, response, context.RequestAborted);
            }
            finally
            {
                requestGate.Release();
            }
        }
        else
        {
            app.Logger.LogInformation("Ignored binary message of length: {Length}", incoming.Length);
            incoming.SetLength(0);
        }
      }
    }
    catch (OperationCanceledException) when (listening.IsCancellationRequested)
    {
      // Expected when the client disconnects or the server is stopping.
    }
    catch (WebSocketException ex)
    {
      app.Logger.LogDebug(ex, "WebSocket connection {ConnectionId} closed unexpectedly", connectionId);
    }
    finally
    {
      await connections.UnregisterAsync(connectionId);
    }
});

// ========== Serve Angular static files ==========
string angularBuildPath = builder.Configuration["Angular:BuildPath"]
    ?? "../www/browser";

var configuredStaticRoot = Path.GetFullPath(
    Path.Combine(Directory.GetCurrentDirectory(), angularBuildPath));
var packagedStaticRoot = Path.Combine(AppContext.BaseDirectory, "www", "browser");
string staticRootPath = Directory.Exists(packagedStaticRoot)
    ? packagedStaticRoot
    : configuredStaticRoot;

app.Logger.LogInformation("Serving Angular from: {Path}", staticRootPath);

if (!Directory.Exists(staticRootPath))
{
    app.Logger.LogWarning("Angular build folder not found: {Path}", staticRootPath);
    Directory.CreateDirectory(staticRootPath);
}

var fileProvider = new PhysicalFileProvider(staticRootPath);

app.UseDefaultFiles(new DefaultFilesOptions
{
    FileProvider = fileProvider,
    RequestPath = ""
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = fileProvider,
    RequestPath = ""
});

app.MapFallbackToFile("index.html", new StaticFileOptions
{
    FileProvider = fileProvider
});

// ========== Start server on configured port ==========
int port = builder.Configuration.GetValue<int>("Port", 5001);
app.Urls.Add($"http://0.0.0.0:{port}");

await app.StartAsync();
var browserUrl = $"http://localhost:{port}";
var versionAtStartup = ReadServerVersion();
Console.WriteLine();
Console.WriteLine($"Beyblade Tournament Manager v{versionAtStartup} is running.");
Console.WriteLine($"Open your browser at: {browserUrl}");
Console.WriteLine("Press Ctrl+C to stop the server.");

if (builder.Configuration.GetValue<bool>("OpenBrowser", true))
{
    try
    {
        Process.Start(new ProcessStartInfo(browserUrl) { UseShellExecute = true });
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Could not open a browser automatically. Visit {Url} manually.", browserUrl);
    }
}

await app.WaitForShutdownAsync();

static string ReadServerVersion()
{
    var versionPath = Path.Combine(AppContext.BaseDirectory, "Version.txt");
    if (!File.Exists(versionPath))
    {
        return "0.1.0";
    }

    var version = File.ReadAllText(versionPath).Trim();
    return string.IsNullOrWhiteSpace(version) ? "0.1.0" : version;
}

static string SerializeEnvelope<TPayload>(
    string type,
    TPayload payload,
    JsonSerializerOptions options,
    Guid? requestId = null)
{
    var envelope = new SocketEnvelope<TPayload>(
        Type: type,
        RequestId: requestId,
        Payload: payload);

    return JsonSerializer.Serialize(envelope, options);
}

static string SerializeError(
    string code,
    string message,
    JsonSerializerOptions options,
    Guid? requestId = null,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? details = null)
{
    return SerializeEnvelope(
        SocketMessageTypes.Error,
        new SocketErrorResponsePayload(
            Code: code,
            Message: message,
            Details: details),
        options,
        requestId);
}

static TPayload? DeserializePayload<TPayload>(
    SocketEnvelope<JsonElement>? envelope,
    JsonElement root,
    string rawMessage,
    JsonSerializerOptions options) where TPayload : class
{
    if (envelope is not null && envelope.Payload.ValueKind == JsonValueKind.Object)
    {
        return JsonSerializer.Deserialize<TPayload>(envelope.Payload.GetRawText(), options);
    }

    if (root.ValueKind == JsonValueKind.Object)
    {
        return JsonSerializer.Deserialize<TPayload>(rawMessage, options);
    }

    return null;
}

static long ExtractTournamentId(JsonElement root, JsonSerializerOptions options)
{
    if (root.ValueKind != JsonValueKind.Object)
    {
        return 0;
    }

    if (root.TryGetProperty("tournamentId", out var idProp) ||
        root.TryGetProperty("TournamentId", out idProp))
    {
        if (idProp.ValueKind == JsonValueKind.Number && idProp.TryGetInt64(out var idVal))
        {
            return idVal;
        }

        if (idProp.ValueKind == JsonValueKind.String && long.TryParse(idProp.GetString(), out var parsedId))
        {
            return parsedId;
        }
    }

    if (root.TryGetProperty("payload", out var payloadProp) && payloadProp.ValueKind == JsonValueKind.Object)
    {
        var payload = JsonSerializer.Deserialize<GetTournamentRequestPayload>(
            payloadProp.GetRawText(),
            options);
        if (payload is not null)
        {
            return payload.TournamentId;
        }
    }

    return 0;
}

static async Task BroadcastTournamentChangedAsync(
    WebSocketConnectionManager connections,
    Guid originatingConnectionId,
    string changeType,
    TournamentSnapshot snapshot,
    JsonSerializerOptions options,
    CancellationToken cancellationToken)
{
    var payload = new TournamentChangedEventPayload(changeType, snapshot);
    var message = SerializeEnvelope(SocketMessageTypes.TournamentChanged, payload, options);
    await connections.BroadcastAsync(message, originatingConnectionId, cancellationToken);
}

static async Task<string> HandleTextMessageAsync(
    string message,
    TournamentStoreService storeService,
    PlayerDirectoryService playerDirectory,
    WebSocketConnectionManager connections,
    RestTargetSettingsService restTargetSettings,
    TournamentRestOutboxService restOutbox,
    Guid connectionId,
    ILogger logger,
    CancellationToken broadcastCancellationToken,
    CancellationToken cancellationToken)
{
    var jsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    Guid? requestId = null;

    try
    {
        using var doc = JsonDocument.Parse(message);
        var root = doc.RootElement;

        var envelope = JsonSerializer.Deserialize<SocketEnvelope<JsonElement>>(
            message,
            jsonOptions);
        requestId = envelope?.RequestId;

        if (string.Equals(envelope?.Type, SocketMessageTypes.SetRestTarget, StringComparison.OrdinalIgnoreCase))
        {
            var request = DeserializePayload<SetRestTargetRequestPayload>(envelope, root, message, jsonOptions);
            if (request is null)
                return SerializeError("INVALID_PAYLOAD", "Invalid REST target settings payload.", jsonOptions, requestId);

            var updated = restTargetSettings.Update(request.Ip, request.Port);
            return SerializeEnvelope(
                SocketMessageTypes.RestTargetUpdated,
                new RestTargetUpdatedResponsePayload(updated.Ip, updated.Port),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.GetPastTournaments, StringComparison.OrdinalIgnoreCase))
        {
            var request = DeserializePayload<GetPastTournamentsRequestPayload>(
                envelope, root, message, jsonOptions);
            var loaded = await storeService.GetPastTournamentsAsync(request, cancellationToken);
            return SerializeEnvelope(SocketMessageTypes.PastTournamentsLoaded, loaded, jsonOptions, requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.GetNextMatch, StringComparison.OrdinalIgnoreCase))
        {
            var request = DeserializePayload<GetNextMatchRequestPayload>(
                envelope, root, message, jsonOptions);
            var tournamentId = request?.TournamentId > 0
                ? request.TournamentId
                : ExtractTournamentId(root, jsonOptions);
            if (tournamentId <= 0)
            {
                return SerializeError("INVALID_TOURNAMENT_ID", "Tournament ID must be a positive integer.", jsonOptions, requestId);
            }

            var loaded = await storeService.GetNextMatchAsync(tournamentId, cancellationToken);
            return SerializeEnvelope(SocketMessageTypes.NextMatchLoaded, loaded, jsonOptions, requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.GetActiveTournaments, StringComparison.OrdinalIgnoreCase))
        {
            var tournaments = await storeService.GetActiveTournamentsAsync(cancellationToken);
            return SerializeEnvelope(
                SocketMessageTypes.ActiveTournamentsLoaded,
                new ActiveTournamentsLoadedResponsePayload(tournaments),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.StartTournament, StringComparison.OrdinalIgnoreCase))
        {
            var startRequest = DeserializePayload<StartTournamentRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (startRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid start-tournament payload.",
                    jsonOptions,
                    requestId);
            }

            var created = await storeService.CreateTournamentAsync(startRequest, cancellationToken);
            var createdSnapshot = await storeService.GetTournamentAsync(created.TournamentId, cancellationToken);
            if (createdSnapshot is not null)
            {
                await BroadcastTournamentChangedAsync(connections, connectionId,
                    TournamentChangeTypeValues.TournamentCreated, createdSnapshot, jsonOptions, broadcastCancellationToken);
            }

            return SerializeEnvelope(
                SocketMessageTypes.TournamentCreated,
                created,
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.GetTournament, StringComparison.OrdinalIgnoreCase))
        {
            long tournamentId = ExtractTournamentId(root, jsonOptions);

            if (tournamentId <= 0)
            {
                return SerializeError(
                    "INVALID_TOURNAMENT_ID",
                    "Tournament ID must be a positive integer.",
                    jsonOptions,
                    requestId);
            }

            var snapshot = await storeService.GetTournamentAsync(tournamentId, cancellationToken);

            if (snapshot is null)
            {
                return SerializeError(
                    "NOT_FOUND",
                    $"Tournament with ID {tournamentId} not found.",
                    jsonOptions,
                    requestId);
            }

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(snapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.RecordMatchResult, StringComparison.OrdinalIgnoreCase))
        {
            var matchRequest = DeserializePayload<RecordMatchResultRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (matchRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid record-match-result payload.",
                    jsonOptions,
                    requestId);
            }

            var updatedSnapshot = await storeService.RecordMatchResultAsync(matchRequest, cancellationToken);
            await restOutbox.QueueSnapshotAsync(updatedSnapshot, cancellationToken);
            var changeType = updatedSnapshot.Tournament.Status == TournamentStatusValues.Completed
                ? TournamentChangeTypeValues.TournamentCompleted
                : TournamentChangeTypeValues.MatchResultRecorded;
            await BroadcastTournamentChangedAsync(connections, connectionId, changeType,
                updatedSnapshot, jsonOptions, broadcastCancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(updatedSnapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.UpdateMatchBeyblades, StringComparison.OrdinalIgnoreCase))
        {
            var updateBeybladesRequest = DeserializePayload<UpdateMatchBeybladesRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (updateBeybladesRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid update-match-beyblades payload.",
                    jsonOptions,
                    requestId);
            }

            var updatedSnapshot = await storeService.UpdateMatchBeybladesAsync(
                updateBeybladesRequest,
                cancellationToken);
            await BroadcastTournamentChangedAsync(
                connections,
                connectionId,
                TournamentChangeTypeValues.MatchBeybladesUpdated,
                updatedSnapshot,
                jsonOptions,
                broadcastCancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(updatedSnapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.GenerateNextRound, StringComparison.OrdinalIgnoreCase))
        {
            var nextRoundRequest = DeserializePayload<GenerateNextRoundRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            long tournamentId = nextRoundRequest?.TournamentId > 0
                ? nextRoundRequest.TournamentId
                : ExtractTournamentId(root, jsonOptions);

            if (tournamentId <= 0)
            {
                return SerializeError(
                    "INVALID_TOURNAMENT_ID",
                    "Tournament ID must be a positive integer.",
                    jsonOptions,
                    requestId);
            }

            var updatedSnapshot = await storeService.GenerateNextRoundAsync(tournamentId, cancellationToken);
            await restOutbox.QueueSnapshotAsync(updatedSnapshot, cancellationToken);
            var changeType = updatedSnapshot.Tournament.Status == TournamentStatusValues.TopCut
                ? TournamentChangeTypeValues.TopCutStarted
                : updatedSnapshot.Tournament.Status == TournamentStatusValues.Completed
                    ? TournamentChangeTypeValues.TournamentCompleted
                    : TournamentChangeTypeValues.RoundGenerated;
            await BroadcastTournamentChangedAsync(connections, connectionId, changeType,
                updatedSnapshot, jsonOptions, broadcastCancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(updatedSnapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.UpdateTournament, StringComparison.OrdinalIgnoreCase))
        {
            var updateRequest = DeserializePayload<UpdateTournamentRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (updateRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid update-tournament payload.",
                    jsonOptions,
                    requestId);
            }

            var updatedSnapshot = await storeService.UpdateTournamentAsync(updateRequest, cancellationToken);
            await restOutbox.QueueSnapshotAsync(updatedSnapshot, cancellationToken);
            await BroadcastTournamentChangedAsync(connections, connectionId,
                TournamentChangeTypeValues.TournamentUpdated, updatedSnapshot, jsonOptions, broadcastCancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(updatedSnapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.DropTournamentPlayer, StringComparison.OrdinalIgnoreCase))
        {
            var dropRequest = DeserializePayload<DropTournamentPlayerRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (dropRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid drop-tournament-player payload.",
                    jsonOptions,
                    requestId);
            }

            var updatedSnapshot = await storeService.DropTournamentPlayerAsync(dropRequest, cancellationToken);
            await restOutbox.QueueSnapshotAsync(updatedSnapshot, cancellationToken);
            await BroadcastTournamentChangedAsync(connections, connectionId,
                TournamentChangeTypeValues.PlayerDropped, updatedSnapshot, jsonOptions, broadcastCancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(updatedSnapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.SwapTournamentPlayer, StringComparison.OrdinalIgnoreCase))
        {
            var swapRequest = DeserializePayload<SwapTournamentPlayerRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (swapRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid swap-tournament-player payload.",
                    jsonOptions,
                    requestId);
            }

            var updatedSnapshot = await storeService.SwapTournamentPlayerAsync(swapRequest, cancellationToken);
            await restOutbox.QueueSnapshotAsync(updatedSnapshot, cancellationToken);
            await BroadcastTournamentChangedAsync(connections, connectionId,
                TournamentChangeTypeValues.PlayerSwapped, updatedSnapshot, jsonOptions, broadcastCancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.TournamentState,
                new TournamentStateResponsePayload(updatedSnapshot),
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.GetPlayers, StringComparison.OrdinalIgnoreCase))
        {
            var getPlayersRequest = DeserializePayload<GetPlayersRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            var loaded = await playerDirectory.GetPlayersAsync(getPlayersRequest, cancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.PlayersLoaded,
                loaded,
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.UpdatePlayer, StringComparison.OrdinalIgnoreCase))
        {
            var updatePlayerRequest = DeserializePayload<UpdatePlayerRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (updatePlayerRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid update-player payload.",
                    jsonOptions,
                    requestId);
            }

            var updatedPlayer = await playerDirectory.UpdatePlayerAsync(updatePlayerRequest, cancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.PlayerUpdated,
                updatedPlayer,
                jsonOptions,
                requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.SetPlayerDisabled, StringComparison.OrdinalIgnoreCase))
        {
            var setDisabledRequest = DeserializePayload<SetPlayerDisabledRequestPayload>(envelope, root, message, jsonOptions);
            if (setDisabledRequest is null)
                return SerializeError("INVALID_PAYLOAD", "Invalid set-player-disabled payload.", jsonOptions, requestId);
            var changed = await playerDirectory.SetPlayerDisabledAsync(setDisabledRequest, cancellationToken);
            return SerializeEnvelope(SocketMessageTypes.PlayerUpdated, changed, jsonOptions, requestId);
        }

        if (string.Equals(envelope?.Type, SocketMessageTypes.CreatePlayer, StringComparison.OrdinalIgnoreCase))
        {
            var createPlayerRequest = DeserializePayload<CreatePlayerRequestPayload>(
                envelope,
                root,
                message,
                jsonOptions);

            if (createPlayerRequest is null)
            {
                return SerializeError(
                    "INVALID_PAYLOAD",
                    "Invalid create-player payload.",
                    jsonOptions,
                    requestId);
            }

            var createdPlayer = await playerDirectory.CreatePlayerAsync(createPlayerRequest, cancellationToken);

            return SerializeEnvelope(
                SocketMessageTypes.PlayerCreated,
                createdPlayer,
                jsonOptions,
                requestId);
        }

        return SerializeError(
            "UNSUPPORTED_MESSAGE_TYPE",
            $"Unsupported message type: {envelope?.Type ?? "(missing)"}",
            jsonOptions,
            requestId);
    }
    catch (KeyNotFoundException ex)
    {
        logger.LogWarning(ex, "Requested resource not found handling WebSocket message");
        return SerializeError("NOT_FOUND", ex.Message, jsonOptions, requestId);
    }
    catch (ArgumentException ex)
    {
        logger.LogWarning(ex, "Validation error handling WebSocket message");
        return SerializeError("VALIDATION_ERROR", ex.Message, jsonOptions, requestId);
    }
    catch (InvalidOperationException ex)
    {
        logger.LogWarning(ex, "Invalid tournament operation handling WebSocket message");
        return SerializeError("INVALID_STATE", ex.Message, jsonOptions, requestId);
    }
    catch (JsonException ex)
    {
        logger.LogWarning(ex, "JSON parse error on WebSocket message");
        return SerializeError("INVALID_JSON", "Malformed JSON message.", jsonOptions, requestId);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Error handling WebSocket message");
        return SerializeError(
            "INTERNAL_ERROR",
            "Failed to process tournament request.",
            jsonOptions,
            requestId);
    }
}