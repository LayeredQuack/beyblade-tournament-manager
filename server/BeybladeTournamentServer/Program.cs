using System.Diagnostics;
using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Hosting;
using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTournamentServices();

// ========== Sending results to QuackStudio ==========
builder.Services.AddHttpClient("TournamentManagerRest", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddHostedService<RestNotificationDispatcher>();

// CORS (needed while developing or if you ever host Angular separately)
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

var app = builder.Build();

// ========== Prepare saved data ==========
await app.Services.GetRequiredService<SavedDataPreparation>().PrepareAsync(app.Lifetime.ApplicationStopping);

// ========== HTTP and WebSocket endpoints ==========
app.UseCors();
app.UseWebSockets(new WebSocketOptions
{
    // Notice laptops and phones that vanished without closing their socket.
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(20)
});

app.MapProfilePictures();
app.MapBackupDownloads();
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
foreach (var url in HostComputer.JoinUrls(port))
{
    Console.WriteLine($"Players on the same network: {url}");
}

if (!app.Services.GetRequiredService<OperatorAccess>().IsPinSet)
{
    Console.WriteLine("No operator PIN yet: open the app on this computer and set one from the cog.");
}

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
