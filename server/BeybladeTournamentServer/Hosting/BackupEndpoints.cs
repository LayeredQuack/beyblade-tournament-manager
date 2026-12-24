using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Services;

namespace BeybladeTournamentServer.Hosting;

public static class BackupEndpoints
{
    /// <summary>Lets the operator keep a copy on another device.</summary>
    public static void MapBackupDownloads(this WebApplication app) =>
        app.MapGet("/api/backups/{fileName}", (string fileName, BackupService backups) =>
                backups.FindFile(fileName) is { } file
                    ? Results.File(file, "application/octet-stream", fileName)
                    : Results.NotFound(new { message = "That backup no longer exists." }))
            .RequireOperator();
}
