using Microsoft.Extensions.FileProviders;

namespace BeybladeTournamentServer.Hosting;

public static class AngularHosting
{
    /// <summary>Serves the built Angular app, preferring the copy packaged next to the server.</summary>
    public static void UseAngularApp(this WebApplication app)
    {
        var packagedRoot = Path.Combine(AppContext.BaseDirectory, "www", "browser");
        var configuredRoot = Path.GetFullPath(Path.Combine(
            Directory.GetCurrentDirectory(),
            app.Configuration["Angular:BuildPath"] ?? "../www/browser"));
        var root = Directory.Exists(packagedRoot) ? packagedRoot : configuredRoot;

        app.Logger.LogInformation("Serving Angular from: {Path}", root);
        if (!Directory.Exists(root))
        {
            app.Logger.LogWarning("Angular build folder not found: {Path}", root);
            Directory.CreateDirectory(root);
        }

        var files = new PhysicalFileProvider(root);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files, RequestPath = "" });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files, RequestPath = "" });
        app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = files });
    }
}
