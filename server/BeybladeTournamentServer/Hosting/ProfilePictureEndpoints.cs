using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Services;
using Microsoft.Extensions.FileProviders;

namespace BeybladeTournamentServer.Hosting;

/// <summary>Profile pictures are uploaded over HTTP (multipart), not <c>/ws</c>.</summary>
public static class ProfilePictureEndpoints
{
    public static void MapProfilePictures(this WebApplication app)
    {
        var uploadsRoot = Path.Combine(app.Environment.ContentRootPath, "uploads");
        Directory.CreateDirectory(Path.Combine(uploadsRoot, "profiles"));
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(uploadsRoot),
            RequestPath = "/uploads"
        });

        app.MapPost("/api/uploads/profile-picture", UploadAsync).DisableAntiforgery().RequireOperator();
    }

    private static async Task<IResult> UploadAsync(
        HttpRequest request,
        ProfilePictureStorage storage,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("ProfilePictureUpload");
        if (!request.HasFormContentType)
        {
            return Rejected("Send the image as multipart/form-data with field 'file'.");
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read profile-picture form");
            return Rejected("Could not read the uploaded file.");
        }

        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null)
        {
            return Rejected("Choose an image file named 'file'.");
        }

        try
        {
            var result = await storage.SaveAsync(file, cancellationToken);
            logger.LogInformation("Stored profile picture {Url} ({Size} bytes)", result.Url, result.SizeBytes);
            return Results.Ok(result);
        }
        catch (ArgumentException ex)
        {
            return Rejected(ex.Message);
        }
    }

    private static IResult Rejected(string message) => Results.BadRequest(new { message });
}
