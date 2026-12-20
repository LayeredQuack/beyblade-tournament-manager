using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BeybladeStream.Contracts;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Integration;

public sealed record PendingRestNotification(
    long Id,
    string EndpointPath,
    string PayloadJson,
    int AttemptCount);

/// <summary>
/// Builds QuackStudio REST notifications and persists them before delivery.
/// The unique event keys make queueing repeatable after retries or server restarts.
/// </summary>
public sealed class TournamentRestOutboxService
{
    public const string RoundWinnersPath = "/roundWinners";
    public const string MatchupsPath = "/api/tournament/matchups";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _connectionString;
    private readonly ILogger<TournamentRestOutboxService> _logger;

    public TournamentRestOutboxService(
        IConfiguration configuration,
        ILogger<TournamentRestOutboxService> logger)
    {
        _connectionString = configuration.GetConnectionString("TournamentDb")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:TournamentDb");
        _logger = logger;
    }

    public async Task QueueSnapshotAsync(
        TournamentSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        if (!snapshot.Tournament.ShouldPostRestUpdates)
            return;

        var pending = new List<(string EventKey, string EndpointPath, string Payload)>();
        foreach (var round in snapshot.Matches
                     .Where(match => string.Equals(match.Stage, MatchStageValues.TopCut, StringComparison.OrdinalIgnoreCase))
                     .GroupBy(match => match.RoundNumber)
                     .OrderBy(group => group.Key))
        {
            if (round.Any(match => !match.IsCompleted))
                continue;

            var tier = ResolveRewardTier(snapshot.Tournament.TopCutSize, round.Key);
            if (tier is null)
                continue;

            var winners = round
                .Where(match => !match.IsBye && match.Player2 is not null && match.WinnerEntryId.HasValue)
                .Select(match => FindPlayer(match, match.WinnerEntryId!.Value))
                .Where(player => player?.ExternalUsername is not null && player.Platform is not null)
                .Select(player => new TournamentWinnerIdentity(player!.ExternalUsername!, player.Platform!))
                .ToArray();

            if (winners.Length == 0)
                continue;

            var eventId = CreateStableEventId($"btm:{snapshot.Tournament.Id}:topcut:round:{round.Key}");
            var request = new RoundWinnersRequest(eventId, tier, winners);
            pending.Add((
                EventKey: $"round-winners:{snapshot.Tournament.Id}:{round.Key}",
                EndpointPath: RoundWinnersPath,
                Payload: JsonSerializer.Serialize(request, JsonOptions)));
        }

        // QuackStudio currently owns one active matchup dropdown. Only the newest
        // REST-linked tournament may replace that snapshot; an older tournament
        // receiving a late result must not overwrite the newer event's choices.
        if (await IsLatestRestLinkedTournamentAsync(snapshot.Tournament.Id, cancellationToken))
        {
            var currentMatchups = snapshot.Matches
                .Where(match => string.Equals(match.Stage, MatchStageValues.TopCut, StringComparison.OrdinalIgnoreCase))
                .Where(match => !match.IsCompleted && !match.IsBye && match.Player2 is not null)
                .Where(match => HasExternalIdentity(match.Player1) && HasExternalIdentity(match.Player2!))
                .OrderBy(match => match.RoundNumber)
                .ThenBy(match => match.BracketSlot)
                .Select((match, position) => new TournamentMatchupInput(
                    MatchupId: $"btm-{snapshot.Tournament.Id}-match-{match.Id}",
                    Position: position,
                    RoundName: ResolveRoundName(snapshot.Tournament.TopCutSize, match.RoundNumber),
                    PlayerOne: ToExternalPlayer(match.Player1)!,
                    PlayerTwo: ToExternalPlayer(match.Player2!)!))
                .ToArray();

            var matchupsRequest = new TournamentMatchupsRequest(
                snapshot.Tournament.Id.ToString(),
                currentMatchups);
            var matchupsPayload = JsonSerializer.Serialize(matchupsRequest, JsonOptions);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(matchupsPayload)))
                .ToLowerInvariant();
            pending.Add((
                EventKey: $"matchups:{snapshot.Tournament.Id}:{hash}:{Guid.NewGuid():N}",
                EndpointPath: MatchupsPath,
                Payload: matchupsPayload));
        }

        if (pending.Count == 0)
            return;

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();

        foreach (var item in pending)
        {
            var now = DateTimeOffset.UtcNow.ToString("O");

            // Matchups are full replacement snapshots. If an earlier snapshot is
            // waiting for retry, it must not arrive after a newer snapshot and
            // restore stale choices in QuackStudio. The single dispatcher sends
            // notifications sequentially, so an in-flight older request finishes
            // before it fetches the newly queued snapshot.
            if (string.Equals(item.EndpointPath, MatchupsPath, StringComparison.Ordinal))
            {
                await using var supersedeCommand = new SqliteCommand(
                    """
                    UPDATE rest_notification_outbox
                    SET delivered_at = @now,
                        last_error = 'Superseded by a newer matchup snapshot'
                    WHERE endpoint_path = @endpointPath
                      AND delivered_at IS NULL
                      AND event_key <> @eventKey;
                    """,
                    connection,
                    transaction);
                supersedeCommand.Parameters.AddWithValue("@now", now);
                supersedeCommand.Parameters.AddWithValue("@endpointPath", item.EndpointPath);
                supersedeCommand.Parameters.AddWithValue("@eventKey", item.EventKey);
                await supersedeCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var command = new SqliteCommand(
                """
                INSERT OR IGNORE INTO rest_notification_outbox (
                    event_key, endpoint_path, payload_json, created_at, next_attempt_at)
                VALUES (@eventKey, @endpointPath, @payload, @now, @now);
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("@eventKey", item.EventKey);
            command.Parameters.AddWithValue("@endpointPath", item.EndpointPath);
            command.Parameters.AddWithValue("@payload", item.Payload);
            command.Parameters.AddWithValue("@now", now);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        _logger.LogDebug("Queued {Count} REST updates for tournament {TournamentId}.",
            pending.Count, snapshot.Tournament.Id);
    }

    public async Task<IReadOnlyList<PendingRestNotification>> GetPendingAsync(
        int limit,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqliteCommand(
            """
            SELECT id, endpoint_path, payload_json, attempt_count
            FROM rest_notification_outbox
            WHERE delivered_at IS NULL AND next_attempt_at <= @now
            ORDER BY id
            LIMIT @limit;
            """,
            connection);
        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 100));

        var results = new List<PendingRestNotification>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new PendingRestNotification(
                reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3)));
        }
        return results;
    }

    public async Task MarkDeliveredAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqliteCommand(
            "UPDATE rest_notification_outbox SET delivered_at = @now, last_error = NULL WHERE id = @id;",
            connection);
        command.Parameters.AddWithValue("@now", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("@id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkFailedAsync(
        PendingRestNotification notification,
        string error,
        CancellationToken cancellationToken = default)
    {
        var nextAttempt = Math.Min(300, Math.Pow(2, Math.Min(notification.AttemptCount, 8)));
        var retryAt = DateTimeOffset.UtcNow.AddSeconds(nextAttempt).ToString("O");
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqliteCommand(
            """
            UPDATE rest_notification_outbox
            SET attempt_count = attempt_count + 1,
                next_attempt_at = @retryAt,
                last_error = @error
            WHERE id = @id AND delivered_at IS NULL;
            """,
            connection);
        command.Parameters.AddWithValue("@retryAt", retryAt);
        command.Parameters.AddWithValue("@error", error.Length > 1000 ? error[..1000] : error);
        command.Parameters.AddWithValue("@id", notification.Id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> IsLatestRestLinkedTournamentAsync(
        long tournamentId,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqliteCommand(
            "SELECT id FROM tournaments WHERE should_post_rest_updates = 1 ORDER BY id DESC LIMIT 1;",
            connection);
        var latestId = await command.ExecuteScalarAsync(cancellationToken);
        if (latestId is null || latestId is DBNull)
            return false;
        return Convert.ToInt64(latestId) == tournamentId;
    }

    private static string CreateStableEventId(string value)
    {
        // QuackStudio requires a GUID event ID. Derive it from the tournament and
        // round so outbox regeneration and HTTP retries always use the same ID.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return new Guid(hash.AsSpan(0, 16)).ToString("D");
    }

    public static string? ResolveRewardTier(int topCutSize, int roundNumber)
    {
        if (topCutSize < 2 || roundNumber < 1)
            return null;

        var fieldSize = 1;
        while (fieldSize < topCutSize && fieldSize < 1024)
            fieldSize *= 2;

        for (var round = 1; round < roundNumber && fieldSize > 1; round++)
            fieldSize /= 2;

        return fieldSize switch
        {
            16 => "top16",
            8 => "top8",
            4 => "top4",
            2 => "champion",
            _ => null
        };
    }

    private static string ResolveRoundName(int topCutSize, int roundNumber)
    {
        var fieldSize = 1;
        while (fieldSize < topCutSize && fieldSize < 1024)
            fieldSize *= 2;
        for (var round = 1; round < roundNumber && fieldSize > 1; round++)
            fieldSize /= 2;
        return $"Top {fieldSize}";
    }

    private static TournamentPlayer? FindPlayer(TournamentMatch match, long entryId)
    {
        if (match.Player1.EntryId == entryId) return match.Player1;
        if (match.Player2?.EntryId == entryId) return match.Player2;
        return null;
    }

    private static bool HasExternalIdentity(TournamentPlayer player) =>
        !string.IsNullOrWhiteSpace(player.ExternalUsername) && !string.IsNullOrWhiteSpace(player.Platform);

    private static TournamentMatchupPlayer? ToExternalPlayer(TournamentPlayer player)
    {
        if (string.IsNullOrWhiteSpace(player.ExternalUsername) || string.IsNullOrWhiteSpace(player.Platform))
            return null;
        return new TournamentMatchupPlayer(player.ExternalUsername, player.Platform, player.Combo);
    }
}
