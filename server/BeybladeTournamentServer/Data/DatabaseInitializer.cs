using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Data;

public class DatabaseInitializer
{
    private readonly string _connectionString;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(IConfiguration configuration, ILogger<DatabaseInitializer> logger)
    {
        _connectionString = configuration.GetConnectionString("TournamentDb")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:TournamentDb");
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        const string schemaSql = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS players (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT NOT NULL UNIQUE,
                display_name TEXT NOT NULL,
                contact_info TEXT NULL,
                profile_picture_url TEXT NULL,
                is_disabled INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL DEFAULT (CURRENT_TIMESTAMP)
            );

            CREATE TABLE IF NOT EXISTS tournaments (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                status TEXT NOT NULL DEFAULT 'Swiss',
                swiss_rounds_total INTEGER NOT NULL DEFAULT 4,
                current_round INTEGER NOT NULL DEFAULT 1,
                top_cut_size INTEGER NOT NULL DEFAULT 8,
                include_third_place_match INTEGER NOT NULL DEFAULT 0,
                should_post_rest_updates INTEGER NOT NULL DEFAULT 0,
                external_tournament_id TEXT NULL,
                stadium_count INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL DEFAULT (CURRENT_TIMESTAMP),
                completed_at TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS tournament_entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                tournament_id INTEGER NOT NULL,
                player_id INTEGER NOT NULL,
                seed INTEGER NOT NULL DEFAULT 0,
                wins INTEGER NOT NULL DEFAULT 0,
                losses INTEGER NOT NULL DEFAULT 0,
                byes INTEGER NOT NULL DEFAULT 0,
                points_given INTEGER NOT NULL DEFAULT 0,
                points_received INTEGER NOT NULL DEFAULT 0,
                three_point_finishes INTEGER NOT NULL DEFAULT 0,
                two_point_finishes INTEGER NOT NULL DEFAULT 0,
                one_point_finishes INTEGER NOT NULL DEFAULT 0,
                is_eliminated INTEGER NOT NULL DEFAULT 0,
                is_dropped INTEGER NOT NULL DEFAULT 0,
                UNIQUE (tournament_id, player_id),
                FOREIGN KEY (tournament_id) REFERENCES tournaments(id) ON DELETE CASCADE,
                FOREIGN KEY (player_id) REFERENCES players(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS matches (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                tournament_id INTEGER NOT NULL,
                stage TEXT NOT NULL DEFAULT 'Swiss',
                round_number INTEGER NOT NULL,
                bracket_slot INTEGER NOT NULL,
                player1_entry_id INTEGER NOT NULL,
                player2_entry_id INTEGER NULL,
                winner_entry_id INTEGER NULL,
                player1_points INTEGER NOT NULL DEFAULT 0,
                player2_points INTEGER NOT NULL DEFAULT 0,
                player1_three_point_finishes INTEGER NOT NULL DEFAULT 0,
                player1_two_point_finishes INTEGER NOT NULL DEFAULT 0,
                player1_one_point_finishes INTEGER NOT NULL DEFAULT 0,
                player2_three_point_finishes INTEGER NOT NULL DEFAULT 0,
                player2_two_point_finishes INTEGER NOT NULL DEFAULT 0,
                player2_one_point_finishes INTEGER NOT NULL DEFAULT 0,
                player1_beyblades TEXT NOT NULL DEFAULT '',
                player2_beyblades TEXT NOT NULL DEFAULT '',
                player1_played_by INTEGER NULL REFERENCES players(id),
                player2_played_by INTEGER NULL REFERENCES players(id),
                stadium INTEGER NULL,
                is_completed INTEGER NOT NULL DEFAULT 0,
                completed_at TEXT NULL,
                FOREIGN KEY (tournament_id) REFERENCES tournaments(id) ON DELETE CASCADE,
                FOREIGN KEY (player1_entry_id) REFERENCES tournament_entries(id),
                FOREIGN KEY (player2_entry_id) REFERENCES tournament_entries(id),
                FOREIGN KEY (winner_entry_id) REFERENCES tournament_entries(id)
            );

            CREATE TABLE IF NOT EXISTS tournament_changes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                tournament_id INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                operator_name TEXT NOT NULL,
                description TEXT NOT NULL,
                before_json TEXT NULL,
                undone_at TEXT NULL,
                undone_by TEXT NULL,
                FOREIGN KEY (tournament_id) REFERENCES tournaments(id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS ix_tournament_changes_tournament
                ON tournament_changes(tournament_id, id);

            CREATE TABLE IF NOT EXISTS player_lifetime_stats (
                player_id INTEGER PRIMARY KEY,
                wins INTEGER NOT NULL DEFAULT 0,
                losses INTEGER NOT NULL DEFAULT 0,
                byes INTEGER NOT NULL DEFAULT 0,
                points_given INTEGER NOT NULL DEFAULT 0,
                points_received INTEGER NOT NULL DEFAULT 0,
                three_point_finishes INTEGER NOT NULL DEFAULT 0,
                two_point_finishes INTEGER NOT NULL DEFAULT 0,
                one_point_finishes INTEGER NOT NULL DEFAULT 0,
                three_point_lost INTEGER NOT NULL DEFAULT 0,
                two_point_lost INTEGER NOT NULL DEFAULT 0,
                one_point_lost INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (player_id) REFERENCES players(id) ON DELETE CASCADE
            );
            """;

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using (var command = new SqliteCommand(schemaSql, connection))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await EnsureIncludeThirdPlaceMatchColumnAsync(connection, cancellationToken);
        await EnsureFinishCountColumnsAsync(connection, cancellationToken);
        await EnsureMatchFinishCountColumnsAsync(connection, cancellationToken);
        await EnsureIsDroppedColumnAsync(connection, cancellationToken);
        await EnsureProfilePictureUrlColumnAsync(connection, cancellationToken);
        await EnsurePlayerIsDisabledColumnAsync(connection, cancellationToken);
        await EnsurePlayerContactInfoColumnAsync(connection, cancellationToken);
        await EnsureMatchBeybladesColumnsAsync(connection, cancellationToken);
        await EnsureMatchPlayedByColumnsAsync(connection, cancellationToken);
        await EnsureRestIntegrationSchemaAsync(connection, cancellationToken);
        await EnsureColumnAsync(connection, "tournaments", "stadium_count", "INTEGER NOT NULL DEFAULT 1", cancellationToken);
        await EnsureColumnAsync(connection, "matches", "stadium", "INTEGER NULL", cancellationToken);

        _logger.LogInformation("SQLite tournament database initialized successfully.");
    }

    private static async Task EnsureColumnAsync(
        SqliteConnection connection,
        string table,
        string column,
        string definition,
        CancellationToken cancellationToken)
    {
        await using var find = new SqliteCommand(
            "SELECT COUNT(*) FROM pragma_table_info(@table) WHERE name = @column COLLATE NOCASE;", connection);
        find.Parameters.AddWithValue("@table", table);
        find.Parameters.AddWithValue("@column", column);
        if (Convert.ToInt32(await find.ExecuteScalarAsync(cancellationToken)) > 0) return;

        await using var add = new SqliteCommand($"ALTER TABLE {table} ADD COLUMN {column} {definition};", connection);
        await add.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task EnsureIncludeThirdPlaceMatchColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var infoCmd = new SqliteCommand("PRAGMA table_info(tournaments);", connection);
        await using var reader = await infoCmd.ExecuteReaderAsync(cancellationToken);

        var hasColumn = false;
        while (await reader.ReadAsync(cancellationToken))
        {
            var colName = reader.GetString(reader.GetOrdinal("name"));
            if (string.Equals(colName, "include_third_place_match", StringComparison.OrdinalIgnoreCase))
            {
                hasColumn = true;
                break;
            }
        }

        if (!hasColumn)
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE tournaments ADD COLUMN include_third_place_match INTEGER NOT NULL DEFAULT 0;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureFinishCountColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(tournament_entries);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
            }
        }

        string[] requiredColumns =
        [
            "three_point_finishes",
            "two_point_finishes",
            "one_point_finishes"
        ];

        foreach (var column in requiredColumns)
        {
            if (!existingColumns.Contains(column))
            {
                var alterSql = $"ALTER TABLE tournament_entries ADD COLUMN {column} INTEGER NOT NULL DEFAULT 0;";
                await using var alterCmd = new SqliteCommand(alterSql, connection);
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    private static async Task EnsureMatchFinishCountColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(matches);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
            }
        }

        string[] requiredColumns =
        [
            "player1_three_point_finishes",
            "player1_two_point_finishes",
            "player1_one_point_finishes",
            "player2_three_point_finishes",
            "player2_two_point_finishes",
            "player2_one_point_finishes"
        ];

        foreach (var column in requiredColumns)
        {
            if (!existingColumns.Contains(column))
            {
                var alterSql = $"ALTER TABLE matches ADD COLUMN {column} INTEGER NOT NULL DEFAULT 0;";
                await using var alterCmd = new SqliteCommand(alterSql, connection);
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    private static async Task EnsureIsDroppedColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(tournament_entries);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
            }
        }

        if (!existingColumns.Contains("is_dropped"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE tournament_entries ADD COLUMN is_dropped INTEGER NOT NULL DEFAULT 0;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureProfilePictureUrlColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(players);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
            }
        }

        if (!existingColumns.Contains("profile_picture_url"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE players ADD COLUMN profile_picture_url TEXT NULL;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsurePlayerIsDisabledColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(players);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
            }
        }

        if (!existingColumns.Contains("is_disabled"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE players ADD COLUMN is_disabled INTEGER NOT NULL DEFAULT 0;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsurePlayerContactInfoColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(players);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
        }

        if (!existingColumns.Contains("contact_info"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE players ADD COLUMN contact_info TEXT NULL;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task EnsureMatchBeybladesColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(matches);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
        }

        foreach (var column in new[] { "player1_beyblades", "player2_beyblades" })
        {
            if (!existingColumns.Contains(column))
            {
                await using var alterCmd = new SqliteCommand(
                    $"ALTER TABLE matches ADD COLUMN {column} TEXT NOT NULL DEFAULT '';",
                    connection);
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    /// <summary>Set only when a roster slot changes hands; see <c>PlayerStatistics</c>.</summary>
    private static async Task EnsureMatchPlayedByColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(matches);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                existingColumns.Add(reader.GetString(reader.GetOrdinal("name")));
        }

        foreach (var column in new[] { "player1_played_by", "player2_played_by" })
        {
            if (!existingColumns.Contains(column))
            {
                await using var alterCmd = new SqliteCommand(
                    $"ALTER TABLE matches ADD COLUMN {column} INTEGER NULL REFERENCES players(id);",
                    connection);
                await alterCmd.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    private static async Task EnsureRestIntegrationSchemaAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        // Existing installations predate the REST integration. Add these columns before
        // creating the index that references external_tournament_id.
        var tournamentColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(tournaments);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                tournamentColumns.Add(reader.GetString(reader.GetOrdinal("name")));
        }

        if (!tournamentColumns.Contains("should_post_rest_updates"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE tournaments ADD COLUMN should_post_rest_updates INTEGER NOT NULL DEFAULT 0;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        if (!tournamentColumns.Contains("external_tournament_id"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE tournaments ADD COLUMN external_tournament_id TEXT NULL;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        const string integrationSchemaSql = """
            CREATE UNIQUE INDEX IF NOT EXISTS ux_tournaments_external_tournament_id
                ON tournaments(external_tournament_id)
                WHERE external_tournament_id IS NOT NULL;

            CREATE TABLE IF NOT EXISTS tournament_rest_entrants (
                tournament_entry_id INTEGER PRIMARY KEY,
                external_username TEXT NOT NULL,
                platform TEXT NOT NULL,
                combo TEXT NULL,
                display_name TEXT NULL,
                FOREIGN KEY (tournament_entry_id) REFERENCES tournament_entries(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS rest_notification_outbox (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                event_key TEXT NOT NULL UNIQUE,
                endpoint_path TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                attempt_count INTEGER NOT NULL DEFAULT 0,
                next_attempt_at TEXT NOT NULL,
                delivered_at TEXT NULL,
                last_error TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_rest_notification_outbox_pending
                ON rest_notification_outbox(delivered_at, next_attempt_at, id);
            """;

        await using var schemaCommand = new SqliteCommand(integrationSchemaSql, connection);
        await schemaCommand.ExecuteNonQueryAsync(cancellationToken);

        // Existing databases already have tournament_rest_entrants without display_name.
        var entrantColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var infoCmd = new SqliteCommand("PRAGMA table_info(tournament_rest_entrants);", connection))
        await using (var reader = await infoCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                entrantColumns.Add(reader.GetString(reader.GetOrdinal("name")));
        }

        if (!entrantColumns.Contains("display_name"))
        {
            await using var alterCmd = new SqliteCommand(
                "ALTER TABLE tournament_rest_entrants ADD COLUMN display_name TEXT NULL;",
                connection);
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }
}