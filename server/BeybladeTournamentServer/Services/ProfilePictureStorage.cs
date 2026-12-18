using System.Globalization;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Stores player profile pictures on disk under <c>uploads/profiles/</c>
/// and exposes them at <c>/uploads/profiles/{file}</c>.
/// Images are accepted over HTTP, not the WebSocket — the /ws loop only
/// reads 4 KB text frames.
/// </summary>
public sealed class ProfilePictureStorage
{
  public const int MaxBytes = 2 * 1024 * 1024;
  public const string UrlPrefix = "/uploads/profiles/";

  private readonly string _directory;
  private readonly ILogger<ProfilePictureStorage> _logger;

  public ProfilePictureStorage(IWebHostEnvironment env, ILogger<ProfilePictureStorage> logger)
  {
    _directory = Path.Combine(env.ContentRootPath, "uploads", "profiles");
    Directory.CreateDirectory(_directory);
    _logger = logger;
  }

  public string DirectoryPath => _directory;

  public async Task<ProfilePictureUploadResult> SaveAsync(
      IFormFile file,
      CancellationToken cancellationToken = default)
  {
    if (file is null || file.Length == 0)
    {
      throw new ArgumentException("Choose an image file to upload.");
    }

    if (file.Length > MaxBytes)
    {
      throw new ArgumentException("Profile pictures must be 2 MB or smaller.");
    }

    await using var stream = file.OpenReadStream();
    var header = new byte[12];
    var read = await stream.ReadAsync(header.AsMemory(0, header.Length), cancellationToken);
    var extension = DetectExtension(header.AsSpan(0, read))
        ?? throw new ArgumentException("Use a JPEG, PNG, WebP, or GIF image.");

    var fileName = string.Create(
        CultureInfo.InvariantCulture,
        $"{Guid.NewGuid():N}{extension}");
    var path = Path.Combine(_directory, fileName);

    await using (var output = new FileStream(
        path,
        FileMode.CreateNew,
        FileAccess.Write,
        FileShare.None,
        bufferSize: 64 * 1024,
        useAsync: true))
    {
      await output.WriteAsync(header.AsMemory(0, read), cancellationToken);
      await stream.CopyToAsync(output, cancellationToken);
    }

    return new ProfilePictureUploadResult(
        Url: UrlPrefix + fileName,
        FileName: fileName,
        SizeBytes: file.Length);
  }

  public void TryDelete(string? url)
  {
    var name = FileNameFromUrl(url);
    if (name is null)
    {
      return;
    }

    var path = Path.Combine(_directory, name);
    try
    {
      if (File.Exists(path))
      {
        File.Delete(path);
      }
    }
    catch (Exception ex)
    {
      _logger.LogWarning(ex, "Could not delete profile picture {Path}", path);
    }
  }

  public static string? NormalizeStoredUrl(string? raw)
  {
    var trimmed = (raw ?? string.Empty).Trim();
    if (trimmed.Length == 0)
    {
      return null;
    }

    if (!trimmed.StartsWith(UrlPrefix, StringComparison.Ordinal))
    {
      throw new ArgumentException(
          "Profile picture URL must be an uploaded file under /uploads/profiles/.");
    }

    var name = trimmed[UrlPrefix.Length..];
    if (name.Length == 0
        || name.Contains('/', StringComparison.Ordinal)
        || name.Contains('\\', StringComparison.Ordinal)
        || name.Contains("..", StringComparison.Ordinal))
    {
      throw new ArgumentException("Invalid profile picture URL.");
    }

    return UrlPrefix + name;
  }

  private static string? FileNameFromUrl(string? url)
  {
    try
    {
      var normalized = NormalizeStoredUrl(url);
      return normalized is null ? null : normalized[UrlPrefix.Length..];
    }
    catch (ArgumentException)
    {
      return null;
    }
  }

  private static string? DetectExtension(ReadOnlySpan<byte> header)
  {
    if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
    {
      return ".jpg";
    }

    if (header.Length >= 8
        && header[0] == 0x89
        && header[1] == 0x50
        && header[2] == 0x4E
        && header[3] == 0x47)
    {
      return ".png";
    }

    if (header.Length >= 6
        && header[0] == (byte)'G'
        && header[1] == (byte)'I'
        && header[2] == (byte)'F')
    {
      return ".gif";
    }

    if (header.Length >= 12
        && header[0] == (byte)'R'
        && header[1] == (byte)'I'
        && header[2] == (byte)'F'
        && header[3] == (byte)'F'
        && header[8] == (byte)'W'
        && header[9] == (byte)'E'
        && header[10] == (byte)'B'
        && header[11] == (byte)'P')
    {
      return ".webp";
    }

    return null;
  }
}

public sealed record ProfilePictureUploadResult(
    string Url,
    string FileName,
    long SizeBytes);
