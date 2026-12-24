using System.Diagnostics;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Hosting;
using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.TournamentLogic;

var builder = WebApplication.CreateBuilder(args);

// ========== Tournament rules and storage ==========
builder.Services.AddSingleton<DatabaseInitializer>();
builder.Services.AddSingleton<TournamentFormatPlanner>();
builder.Services.AddSingleton<SwissPairingEngine>();
builder.Services.AddSingleton<SingleEliminationBracketEngine>();
builder.Services.AddSingleton<TournamentProgression>();
builder.Services.AddSingleton<TournamentDbAccess>();
builder.Services.AddSingleton<TournamentQueryService>();
builder.Services.AddSingleton<TournamentLifecycleService>();
builder.Services.AddSingleton<MatchResultService>();
builder.Services.AddSingleton<MatchBeybladesService>();
builder.Services.AddSingleton<RoundProgressionService>();
builder.Services.AddSingleton<TournamentEditService>();
builder.Services.AddSingleton<PlayerDirectoryService>();
builder.Services.AddSingleton<ProfilePictureStorage>();

// ========== Live updates and QuackStudio ==========
builder.Services.AddTournamentSocket();
builder.Services.AddSingleton<RestTargetSettingsService>();
builder.Services.AddSingleton<TournamentRestOutboxService>();
builder.Services.AddHttpClient("TournamentManagerRest", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHostedService<RestNotificationDispatcher>();

// CORS (needed while developing or if you ever host Angular separately)
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();

// ========== Prepare saved data ==========
var stopping = app.Lifetime.ApplicationStopping;
await app.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync(stopping);

// Rebuild any missing REST notifications from persisted REST-linked tournament state.
var restOutbox = app.Services.GetRequiredService<TournamentRestOutboxService>();
var restTournaments = await app.Services.GetRequiredService<TournamentQueryService>()
    .GetRestLinkedTournamentsAsync(stopping);
foreach (var restTournament in restTournaments)
{
    await restOutbox.QueueSnapshotAsync(restTournament, stopping);
}

// ========== HTTP and WebSocket endpoints ==========
app.UseCors();
app.UseWebSockets(new WebSocketOptions
{
    // Notice laptops and phones that vanished without closing their socket.
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(20)
});

app.MapProfilePictures();
app.MapTournamentRest();
app.MapTournamentSocket();
app.UseAngularApp();

// ========== Start server on configured port ==========
var port = app.Configuration.GetValue("Port", 5001);
app.Urls.Add($"http://0.0.0.0:{port}");
await app.StartAsync();

var browserUrl = $"http://localhost:{port}";
Console.WriteLine();
Console.WriteLine($"Beyblade Tournament Manager v{ServerVersion.Read()} is running.");
Console.WriteLine($"Open your browser at: {browserUrl}");
Console.WriteLine("Press Ctrl+C to stop the server.");

if (app.Configuration.GetValue("OpenBrowser", true))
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
