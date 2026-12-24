using System.Globalization;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

/// <summary>
/// Copies of the whole database, one file each, in a folder next to it. Any <c>.db</c> file put
/// into that folder can be restored. Photos and the operator PIN are not part of a backup.
/// </summary>
public sealed class BackupService(
    SavedDataLocation location,
    TournamentDbAccess db,
    SavedDataPreparation preparation,
    ILogger<BackupService> logger)
{
    private const int MaxBackups = 60;
    private const string TimeFormat = "yyyyMMdd-HHmmssfff";

    public BackupsLoadedResponsePayload List() => new(location.BackupFolder, FindAll());

    public async Task<BackupInfo> CreateAsync(string label, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(location.BackupFolder);
        var words = new string(label.Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var time = DateTimeOffset.UtcNow;
        while (Directory.EnumerateFiles(location.BackupFolder, $"{Format(time)}_*").Any()) time = time.AddMilliseconds(1);
        var fileName = $"{Format(time)}_{string.Join('-', words)}.db";
        var file = Path.Combine(location.BackupFolder, fileName);

        // Written under another name first, so that a half-written file is never offered for restoring.
        var temporary = file + ".tmp";
        await using (var source = await db.OpenConnectionAsync(cancellationToken))
        await using (var copy = OpenFile(temporary, SqliteOpenMode.ReadWriteCreate))
        {
            source.BackupDatabase(copy);

            // Without a write-ahead log beside it, the backup is one file that can be copied anywhere.
            await using var singleFile = new SqliteCommand("PRAGMA journal_mode = DELETE;", copy);
            await singleFile.ExecuteScalarAsync(cancellationToken);
        }

        File.Move(temporary, file);
        DeleteOldest();
        logger.LogInformation("Saved backup {File}", file);
        return Describe(new FileInfo(file));
    }

    /// <summary>Replaces all tournament data. The data it replaces is backed up first.</summary>
    public async Task<BackupInfo> RestoreAsync(string? fileName, CancellationToken cancellationToken = default)
    {
        // Only names from the list are accepted, so a request can never reach another folder.
        var backup = FindAll().FirstOrDefault(item => item.FileName == fileName)
            ?? throw new KeyNotFoundException("That backup no longer exists.");
        var file = Path.Combine(location.BackupFolder, backup.FileName);

        await using (var source = OpenFile(file, SqliteOpenMode.ReadOnly))
        {
            await RefuseIfUnusableAsync(source, cancellationToken);
            await CreateAsync("Before restoring", cancellationToken);
            await ReplaceDatabaseAsync(source, cancellationToken);
        }

        await preparation.PrepareAsync(cancellationToken);
        logger.LogWarning("Restored backup {File}", file);
        return backup;
    }

    /// <summary>The full path of a listed backup, or null.</summary>
    public string? FindFile(string fileName) =>
        FindAll().Any(item => item.FileName == fileName) ? Path.Combine(location.BackupFolder, fileName) : null;

    private async Task ReplaceDatabaseAsync(SqliteConnection source, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var live = await db.OpenConnectionAsync(cancellationToken);
                source.BackupDatabase(live);
                return;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 && attempt < 20)
            {
                // The QuackStudio sender is reading; it is done within moments.
                await Task.Delay(100, cancellationToken);
            }
        }
    }

    private static async Task RefuseIfUnusableAsync(SqliteConnection source, CancellationToken cancellationToken)
    {
        try
        {
            await using var check = new SqliteCommand("PRAGMA integrity_check;", source);
            var healthy = await check.ExecuteScalarAsync(cancellationToken) as string == "ok";
            await using var tables = new SqliteCommand(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('players', 'tournaments', 'matches', 'tournament_entries');",
                source);
            if (healthy && Convert.ToInt32(await tables.ExecuteScalarAsync(cancellationToken)) == 4) return;
        }
        catch (SqliteException)
        {
            // Not a database at all.
        }

        throw new InvalidOperationException("That file is damaged or is not a tournament backup. Nothing was changed.");
    }

    private List<BackupInfo> FindAll()
    {
        var folder = new DirectoryInfo(location.BackupFolder);
        return folder.Exists
            ? folder.EnumerateFiles("*.db").Select(Describe).OrderByDescending(item => item.CreatedAt).ToList()
            : [];
    }

    private void DeleteOldest()
    {
        // Only files this class named; anything the operator put here stays.
        foreach (var old in FindAll().Where(item => TryReadTime(item.FileName, out _)).Skip(MaxBackups))
        {
            try
            {
                File.Delete(Path.Combine(location.BackupFolder, old.FileName));
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Could not delete old backup {File}", old.FileName);
            }
        }
    }

    private static BackupInfo Describe(FileInfo file)
    {
        var name = Path.GetFileNameWithoutExtension(file.Name);
        var isOurs = TryReadTime(file.Name, out var createdAt);
        return new BackupInfo(
            file.Name,
            isOurs ? name[(TimeFormat.Length + 1)..].Replace('-', ' ') : name,
            isOurs ? createdAt : new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero),
            file.Length);
    }

    private static string Format(DateTimeOffset time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    private static bool TryReadTime(string fileName, out DateTimeOffset time)
    {
        time = default;
        return fileName.Length > TimeFormat.Length && fileName[TimeFormat.Length] == '_' &&
            DateTimeOffset.TryParseExact(
                fileName[..TimeFormat.Length],
                TimeFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out time);
    }

    private static SqliteConnection OpenFile(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = mode,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }
}
