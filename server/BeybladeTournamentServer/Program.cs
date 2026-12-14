using System.Net.WebSockets;
using System.Text;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// ========== Services ==========
// Register Beyblade tournament services, DbContext, and hubs here as you build them.

// CORS (needed while developing or hosting Angular separately)
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngularClient", policy =>
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader());
});

var app = builder.Build();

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

    var buffer = new byte[1024 * 4];

    while (webSocket.State == WebSocketState.Open)
    {
        var result = await webSocket.ReceiveAsync(
            new ArraySegment<byte>(buffer), CancellationToken.None);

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

            // Echo back with prefix
            string response = $"server: {message}";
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