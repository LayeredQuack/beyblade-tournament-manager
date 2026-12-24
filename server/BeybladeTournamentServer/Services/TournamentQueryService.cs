using BeybladeTournamentServer.SocketMessage;
using Microsoft.Data.Sqlite;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentQueryService
{
  private readonly TournamentDbAccess _db;

  public TournamentQueryService(TournamentDbAccess db)
  {
    _db = db;
  }

  public async Task<IReadOnlyList<TournamentSnapshot>> GetActiveTournamentsAsync(
      CancellationToken cancellationToken = default)
  {
    await using var connection = await _db.OpenConnectionAsync(cancellationToken);

    const string sql = """
            SELECT id
            FROM tournaments
            WHERE status != @completedStatus
            ORDER BY id DESC;
            """;

    var tournamentIds = new List<long>();
    await using (var cmd = new SqliteCommand(sql, connection))
    {
      cmd.Parameters.AddWithValue("@completedStatus", TournamentStatusValues.Completed);
      await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
      while (await reader.ReadAsync(cancellationToken))
      {
        tournamentIds.Add(reader.GetInt64(0));
      }
    }

    var snapshots = new List<TournamentSnapshot>(tournamentIds.Count);
    foreach (var id in tournamentIds)
    {
      var snapshot = await GetTournamentAsync(id, cancellationToken);
      if (snapshot is not null)
      {
        snapshots.Add(snapshot);
      }
    }

    return snapshots;
  }


  public async Task<IReadOnlyList<TournamentSnapshot>> GetRestLinkedTournamentsAsync(
      CancellationToken cancellationToken = default)
  {
    await using var connection = await _db.OpenConnectionAsync(cancellationToken);
    var ids = new List<long>();
    await using (var command = new SqliteCommand(
        "SELECT id FROM tournaments WHERE should_post_rest_updates = 1 ORDER BY id;", connection))
    await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
    {
      while (await reader.ReadAsync(cancellationToken))
        ids.Add(reader.GetInt64(0));
    }

    var snapshots = new List<TournamentSnapshot>(ids.Count);
    foreach (var id in ids)
    {
      var snapshot = await GetTournamentAsync(id, cancellationToken);
      if (snapshot is not null) snapshots.Add(snapshot);
    }
    return snapshots;
  }

  public async Task<PastTournamentsLoadedResponsePayload> GetPastTournamentsAsync(
      GetPastTournamentsRequestPayload? request,
      CancellationToken cancellationToken = default)
  {
    var limit = Math.Clamp(request?.Limit ?? 100, 1, 100);
    var offset = Math.Max(request?.Offset ?? 0, 0);
    await using var connection = await _db.OpenConnectionAsync(cancellationToken);

    const string countSql = "SELECT COUNT(*) FROM tournaments WHERE status = @completedStatus;";
    int totalCount;
    await using (var countCommand = new SqliteCommand(countSql, connection))
    {
      countCommand.Parameters.AddWithValue("@completedStatus", TournamentStatusValues.Completed);
      totalCount = Convert.ToInt32(await countCommand.ExecuteScalarAsync(cancellationToken));
    }

    var sql = $"""
        SELECT t.id, t.name, t.status, t.swiss_rounds_total, t.current_round,
               t.top_cut_size, COUNT(te.id) AS player_count, t.created_at,
               t.completed_at, t.include_third_place_match,
               COALESCE(
                   (
                       SELECT COALESCE(champion_rest.display_name, champion.display_name)
                       FROM matches final_match
                       JOIN tournament_entries champion_entry
                         ON champion_entry.id = final_match.winner_entry_id
                       JOIN players champion ON champion.id = champion_entry.player_id
                       LEFT JOIN tournament_rest_entrants champion_rest
                         ON champion_rest.tournament_entry_id = champion_entry.id
                       WHERE final_match.tournament_id = t.id
                         AND final_match.stage = 'TopCut'
                         AND final_match.is_completed = 1
                         AND final_match.round_number = (
                             SELECT MAX(last_round.round_number)
                             FROM matches last_round
                             WHERE last_round.tournament_id = t.id
                               AND last_round.stage = 'TopCut'
                         )
                       ORDER BY final_match.bracket_slot
                       LIMIT 1
                   ),
                   (
                       SELECT COALESCE(standings_rest.display_name, standings_player.display_name)
                       FROM tournament_entries standings_entry
                       JOIN players standings_player ON standings_player.id = standings_entry.player_id
                       LEFT JOIN tournament_rest_entrants standings_rest
                         ON standings_rest.tournament_entry_id = standings_entry.id
                       WHERE standings_entry.tournament_id = t.id
                       ORDER BY {TournamentStandingsOrder.Sql}
                       LIMIT 1
                   )
               ) AS champion_name,
               t.should_post_rest_updates
        FROM tournaments t
        LEFT JOIN tournament_entries te ON te.tournament_id = t.id
        WHERE t.status = @completedStatus
        GROUP BY t.id
        ORDER BY COALESCE(t.completed_at, t.created_at) DESC, t.id DESC
        LIMIT @limit OFFSET @offset;
        """;

    var tournaments = new List<TournamentSummary>();
    await using (var command = new SqliteCommand(sql, connection))
    {
      command.Parameters.AddWithValue("@completedStatus", TournamentStatusValues.Completed);
      command.Parameters.AddWithValue("@limit", limit);
      command.Parameters.AddWithValue("@offset", offset);
      await using var reader = await command.ExecuteReaderAsync(cancellationToken);
      while (await reader.ReadAsync(cancellationToken))
      {
        tournaments.Add(new TournamentSummary(
            Id: reader.GetInt64(0),
            Name: reader.GetString(1),
            Status: reader.GetString(2),
            SwissRoundsTotal: reader.GetInt32(3),
            CurrentRound: reader.GetInt32(4),
            TopCutSize: reader.GetInt32(5),
            PlayerCount: reader.GetInt32(6),
            CreatedAt: ParseTimestamp(reader.GetString(7)),
            CompletedAt: reader.IsDBNull(8) ? null : ParseTimestamp(reader.GetString(8)),
            IncludeThirdPlaceMatch: reader.GetInt32(9) != 0,
            ChampionName: reader.IsDBNull(10) ? null : reader.GetString(10),
            ShouldPostRestUpdates: reader.GetInt32(11) != 0));
      }
    }

    return new PastTournamentsLoadedResponsePayload(tournaments, totalCount, limit, offset);
  }

  public async Task<NextMatchLoadedResponsePayload> GetNextMatchAsync(
      long tournamentId,
      CancellationToken cancellationToken = default)
  {
    var snapshot = await GetTournamentAsync(tournamentId, cancellationToken);
    var nextMatch = snapshot?.Matches
        .Where(match => !match.IsCompleted && !match.IsBye && match.Player2 is not null)
        .OrderBy(match => match.RoundNumber)
        .ThenBy(match => match.BracketSlot)
        .ThenBy(match => match.Id)
        .FirstOrDefault();

    if (snapshot is null)
    {
      throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
    }

    var status = nextMatch is not null
        ? NextMatchStatusValues.MatchAvailable
        : snapshot.Tournament.Status == TournamentStatusValues.Completed
            ? NextMatchStatusValues.TournamentCompleted
            : snapshot.Tournament.Status == TournamentStatusValues.Swiss &&
              snapshot.Tournament.CurrentRound < snapshot.Tournament.SwissRoundsTotal
                ? NextMatchStatusValues.NextRoundRequired
                : snapshot.Tournament.Status == TournamentStatusValues.Swiss && snapshot.Tournament.TopCutSize > 0
                    ? NextMatchStatusValues.TopCutRequired
                    : NextMatchStatusValues.RoundComplete;

    return new NextMatchLoadedResponsePayload(tournamentId, status, nextMatch);
  }

  private static DateTimeOffset ParseTimestamp(string value) =>
      DateTimeOffset.TryParse(value, out var parsed) ? parsed : DateTimeOffset.MinValue;

  public async Task<TournamentSnapshot?> GetTournamentAsync(
      long tournamentId,
      CancellationToken cancellationToken = default)
  {
    await using var connection = await _db.OpenConnectionAsync(cancellationToken);

    const string tournamentSql = """
            SELECT
                t.id,
                t.name,
                t.status,
                t.swiss_rounds_total,
                t.current_round,
                t.top_cut_size,
                COUNT(te.id) AS player_count,
                t.include_third_place_match,
                t.created_at,
                t.completed_at,
                t.should_post_rest_updates
            FROM tournaments t
            LEFT JOIN tournament_entries te ON te.tournament_id = t.id
            WHERE t.id = @tournamentId
            GROUP BY t.id;
            """;

    TournamentSummary? summary = null;
    await using (var cmd = new SqliteCommand(tournamentSql, connection))
    {
      cmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
      if (await reader.ReadAsync(cancellationToken))
      {
        summary = new TournamentSummary(
            Id: reader.GetInt64(0),
            Name: reader.GetString(1),
            Status: reader.GetString(2),
            SwissRoundsTotal: reader.GetInt32(3),
            CurrentRound: reader.GetInt32(4),
            TopCutSize: reader.GetInt32(5),
            PlayerCount: reader.GetInt32(6),
            CreatedAt: ParseTimestamp(reader.GetString(8)),
            CompletedAt: reader.IsDBNull(9) ? null : ParseTimestamp(reader.GetString(9)),
            IncludeThirdPlaceMatch: reader.GetInt32(7) != 0,
            ShouldPostRestUpdates: reader.GetInt32(10) != 0
        );
      }
    }

    if (summary is null)
    {
      throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
    }

    var entriesSql = $"""
            SELECT
                te.id,
                te.player_id,
                p.username,
                COALESCE(tre.display_name, p.display_name) AS display_name,
                te.seed,
                te.is_eliminated,
                te.is_dropped,
                te.wins,
                te.losses,
                te.byes,
                te.points_given,
                te.points_received,
                te.three_point_finishes,
                te.two_point_finishes,
                te.one_point_finishes,
                tre.external_username,
                tre.platform,
                tre.combo,
                p.profile_picture_url
            FROM tournament_entries te
            JOIN players p ON te.player_id = p.id
            LEFT JOIN tournament_rest_entrants tre ON tre.tournament_entry_id = te.id
            WHERE te.tournament_id = @tournamentId
            ORDER BY
                {TournamentStandingsOrder.Sql};
            """;

    var players = new List<TournamentPlayer>();
    var standings = new List<TournamentStanding>();
    var playersByEntryId = new Dictionary<long, TournamentPlayer>();

    await using (var entriesCmd = new SqliteCommand(entriesSql, connection))
    {
      entriesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      await using var reader2 = await entriesCmd.ExecuteReaderAsync(cancellationToken);

      var rank = 0;
      while (await reader2.ReadAsync(cancellationToken))
      {
        rank++;
        var entryId = reader2.GetInt64(0);
        var playerId = reader2.GetInt64(1);
        var username = reader2.GetString(2);
        var displayName = reader2.GetString(3);
        var seed = reader2.GetInt32(4);
        var isEliminated = reader2.GetInt32(5) != 0;
        var isDropped = reader2.GetInt32(6) != 0;
        var wins = reader2.GetInt32(7);
        var losses = reader2.GetInt32(8);
        var byes = reader2.GetInt32(9);
        var pointsGiven = reader2.GetInt32(10);
        var pointsReceived = reader2.GetInt32(11);
        var threePointFinishes = reader2.GetInt32(12);
        var twoPointFinishes = reader2.GetInt32(13);
        var onePointFinishes = reader2.GetInt32(14);

        var player = new TournamentPlayer(
            EntryId: entryId,
            PlayerId: playerId,
            Username: username,
            DisplayName: displayName,
            ProfilePictureUrl: reader2.IsDBNull(18) ? null : reader2.GetString(18),
            Seed: seed,
            IsEliminated: isEliminated,
            IsDropped: isDropped,
            ExternalUsername: reader2.IsDBNull(15) ? null : reader2.GetString(15),
            Platform: reader2.IsDBNull(16) ? null : reader2.GetString(16),
            Combo: reader2.IsDBNull(17) ? null : reader2.GetString(17)
        );

        players.Add(player);
        playersByEntryId[entryId] = player;

        standings.Add(new TournamentStanding(
            Rank: rank,
            Player: player,
            Wins: wins,
            Losses: losses,
            Byes: byes,
            PointsGiven: pointsGiven,
            PointsReceived: pointsReceived,
            PointDifferential: pointsGiven - pointsReceived,
            ThreePointFinishes: threePointFinishes,
            TwoPointFinishes: twoPointFinishes,
            OnePointFinishes: onePointFinishes
        ));
      }
    }

    const string matchesSql = """
            SELECT
                m.id,
                m.tournament_id,
                m.stage,
                m.round_number,
                m.bracket_slot,
                m.player1_entry_id,
                m.player2_entry_id,
                m.winner_entry_id,
                m.player1_points,
                m.player2_points,
                m.is_completed,
                m.completed_at,
                COALESCE(m.player1_three_point_finishes, 0),
                COALESCE(m.player1_two_point_finishes, 0),
                COALESCE(m.player1_one_point_finishes, 0),
                COALESCE(m.player2_three_point_finishes, 0),
                COALESCE(m.player2_two_point_finishes, 0),
                COALESCE(m.player2_one_point_finishes, 0),
                COALESCE(m.player1_beyblades, ''),
                COALESCE(m.player2_beyblades, '')
            FROM matches m
            WHERE m.tournament_id = @tournamentId
            ORDER BY m.round_number, m.bracket_slot, m.id;
            """;

    var matches = new List<TournamentMatch>();
    await using (var matchesCmd = new SqliteCommand(matchesSql, connection))
    {
      matchesCmd.Parameters.AddWithValue("@tournamentId", tournamentId);
      await using var matchReader = await matchesCmd.ExecuteReaderAsync(cancellationToken);

      while (await matchReader.ReadAsync(cancellationToken))
      {
        var id = matchReader.GetInt64(0);
        var tournamentIdVal = matchReader.GetInt64(1);
        var stage = matchReader.GetString(2);
        var roundNumber = matchReader.GetInt32(3);
        var bracketSlot = matchReader.GetInt32(4);
        var player1EntryId = matchReader.GetInt64(5);
        var player2EntryId = matchReader.IsDBNull(6) ? (long?)null : matchReader.GetInt64(6);
        var winnerEntryId = matchReader.IsDBNull(7) ? (long?)null : matchReader.GetInt64(7);
        var player1Points = matchReader.IsDBNull(8) ? (int?)null : matchReader.GetInt32(8);
        var player2Points = matchReader.IsDBNull(9) ? (int?)null : matchReader.GetInt32(9);
        var isCompleted = matchReader.GetInt32(10) != 0;
        DateTimeOffset? completedAt = null;
        if (!matchReader.IsDBNull(11) && DateTimeOffset.TryParse(matchReader.GetString(11), out var parsedCompleted))
        {
          completedAt = parsedCompleted;
        }
        var player1ThreePointFinishes = matchReader.GetInt32(12);
        var player1TwoPointFinishes = matchReader.GetInt32(13);
        var player1OnePointFinishes = matchReader.GetInt32(14);
        var player2ThreePointFinishes = matchReader.GetInt32(15);
        var player2TwoPointFinishes = matchReader.GetInt32(16);
        var player2OnePointFinishes = matchReader.GetInt32(17);
        var player1Beyblades = matchReader.GetString(18);
        var player2Beyblades = matchReader.GetString(19);

        if (!playersByEntryId.TryGetValue(player1EntryId, out var p1))
        {
          continue;
        }

        TournamentPlayer? p2 = null;
        if (player2EntryId.HasValue && playersByEntryId.TryGetValue(player2EntryId.Value, out var foundP2))
        {
          p2 = foundP2;
        }

        var isBye = p2 is null;

        matches.Add(new TournamentMatch(
            Id: id,
            TournamentId: tournamentIdVal,
            Stage: stage,
            RoundNumber: roundNumber,
            BracketSlot: bracketSlot,
            Player1: p1,
            Player2: p2,
            WinnerEntryId: winnerEntryId,
            Player1Points: player1Points,
            Player2Points: player2Points,
            IsBye: isBye,
            IsCompleted: isCompleted,
            CompletedAt: completedAt,
            Player1ThreePointFinishes: player1ThreePointFinishes,
            Player1TwoPointFinishes: player1TwoPointFinishes,
            Player1OnePointFinishes: player1OnePointFinishes,
            Player2ThreePointFinishes: player2ThreePointFinishes,
            Player2TwoPointFinishes: player2TwoPointFinishes,
            Player2OnePointFinishes: player2OnePointFinishes,
            Player1Beyblades: player1Beyblades,
            Player2Beyblades: player2Beyblades
        ));
      }
    }

    return new TournamentSnapshot(
        Tournament: summary,
        Players: players,
        Standings: standings,
        Matches: matches
    );
  }
}