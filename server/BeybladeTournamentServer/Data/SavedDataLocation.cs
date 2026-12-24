using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Data;

/// <summary>Where this installation keeps its files. Everything sits next to the database.</summary>
public sealed class SavedDataLocation
{
    public SavedDataLocation(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("TournamentDb")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:TournamentDb");
        DatabaseFile = Path.GetFullPath(new SqliteConnectionStringBuilder(connectionString).DataSource);

        var withoutExtension = Path.Combine(
            Path.GetDirectoryName(DatabaseFile)!, Path.GetFileNameWithoutExtension(DatabaseFile));
        BackupFolder = withoutExtension + "-backups";
        OperatorFile = withoutExtension + ".operator.json";
    }

    public string DatabaseFile { get; }

    public string BackupFolder { get; }

    /// <summary>Kept outside the database so that restoring a backup never changes who can log in.</summary>
    public string OperatorFile { get; }
}
