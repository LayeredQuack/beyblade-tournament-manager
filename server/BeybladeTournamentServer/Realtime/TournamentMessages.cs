using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Realtime;

/// <summary>Messages that read or change a tournament.</summary>
public sealed class TournamentMessages : ISocketMessageModule
{
    private readonly TournamentQueryService _query;
    private readonly TournamentLifecycleService _lifecycle;
    private readonly MatchResultService _matchResults;
    private readonly MatchBeybladesService _matchBeyblades;
    private readonly RoundProgressionService _progression;
    private readonly TournamentEditService _edits;
    private readonly TournamentRestOutboxService _restOutbox;

    public TournamentMessages(
        TournamentQueryService query,
        TournamentLifecycleService lifecycle,
        MatchResultService matchResults,
        MatchBeybladesService matchBeyblades,
        RoundProgressionService progression,
        TournamentEditService edits,
        TournamentRestOutboxService restOutbox)
    {
        _query = query;
        _lifecycle = lifecycle;
        _matchResults = matchResults;
        _matchBeyblades = matchBeyblades;
        _progression = progression;
        _edits = edits;
        _restOutbox = restOutbox;

        Handlers = new Dictionary<string, SocketMessageHandler>
        {
            [SocketMessageTypes.GetActiveTournaments] = GetActiveAsync,
            [SocketMessageTypes.GetPastTournaments] = GetPastAsync,
            [SocketMessageTypes.GetTournament] = GetOneAsync,
            [SocketMessageTypes.GetNextMatch] = GetNextMatchAsync,
            [SocketMessageTypes.StartTournament] = StartAsync,
            [SocketMessageTypes.UpdateTournament] = UpdateAsync,
            [SocketMessageTypes.DropTournamentPlayer] = DropPlayerAsync,
            [SocketMessageTypes.SwapTournamentPlayer] = SwapPlayerAsync,
            [SocketMessageTypes.RecordMatchResult] = RecordMatchResultAsync,
            [SocketMessageTypes.UpdateMatchBeyblades] = UpdateMatchBeybladesAsync,
            [SocketMessageTypes.GenerateNextRound] = GenerateNextRoundAsync
        };
    }

    public IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    private async Task<SocketReply> GetActiveAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.ActiveTournamentsLoaded,
            new ActiveTournamentsLoadedResponsePayload(await _query.GetActiveTournamentsAsync(cancellationToken)));

    private async Task<SocketReply> GetPastAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.PastTournamentsLoaded,
            await _query.GetPastTournamentsAsync(request.Read<GetPastTournamentsRequestPayload>(), cancellationToken));

    private async Task<SocketReply> GetOneAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var tournamentId = request.ReadTournamentId();
        if (tournamentId <= 0) return InvalidTournamentId();

        var snapshot = await _query.GetTournamentAsync(tournamentId, cancellationToken)
            ?? throw new KeyNotFoundException($"Tournament with ID {tournamentId} not found.");
        return SocketReply.State(snapshot);
    }

    private async Task<SocketReply> GetNextMatchAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var tournamentId = request.ReadTournamentId();
        if (tournamentId <= 0) return InvalidTournamentId();

        return new SocketReply(
            SocketMessageTypes.NextMatchLoaded,
            await _query.GetNextMatchAsync(tournamentId, cancellationToken));
    }

    private async Task<SocketReply> StartAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var created = await _lifecycle.CreateTournamentAsync(
            request.Read<StartTournamentRequestPayload>(), cancellationToken);
        var snapshot = await _query.GetTournamentAsync(created.TournamentId, cancellationToken);

        return new SocketReply(
            SocketMessageTypes.TournamentCreated,
            created,
            snapshot is null ? null : new TournamentChange(TournamentChangeTypeValues.TournamentCreated, snapshot));
    }

    private async Task<SocketReply> UpdateAsync(SocketRequest request, CancellationToken cancellationToken) =>
        await ChangedAsync(
            await _edits.UpdateTournamentAsync(request.Read<UpdateTournamentRequestPayload>(), cancellationToken),
            TournamentChangeTypeValues.TournamentUpdated,
            cancellationToken);

    private async Task<SocketReply> DropPlayerAsync(SocketRequest request, CancellationToken cancellationToken) =>
        await ChangedAsync(
            await _edits.DropPlayerAsync(request.Read<DropTournamentPlayerRequestPayload>(), cancellationToken),
            TournamentChangeTypeValues.PlayerDropped,
            cancellationToken);

    private async Task<SocketReply> SwapPlayerAsync(SocketRequest request, CancellationToken cancellationToken) =>
        await ChangedAsync(
            await _edits.SwapPlayerAsync(request.Read<SwapTournamentPlayerRequestPayload>(), cancellationToken),
            TournamentChangeTypeValues.PlayerSwapped,
            cancellationToken);

    private async Task<SocketReply> RecordMatchResultAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var snapshot = await _matchResults.RecordMatchResultAsync(
            request.Read<RecordMatchResultRequestPayload>(), cancellationToken);
        return await ChangedAsync(
            snapshot,
            snapshot.Tournament.Status == TournamentStatusValues.Completed
                ? TournamentChangeTypeValues.TournamentCompleted
                : TournamentChangeTypeValues.MatchResultRecorded,
            cancellationToken);
    }

    /// <summary>QuackStudio is never told about combos, so nothing is queued for it here.</summary>
    private async Task<SocketReply> UpdateMatchBeybladesAsync(SocketRequest request, CancellationToken cancellationToken) =>
        SocketReply.State(
            await _matchBeyblades.UpdateAsync(request.Read<UpdateMatchBeybladesRequestPayload>(), cancellationToken),
            TournamentChangeTypeValues.MatchBeybladesUpdated);

    private async Task<SocketReply> GenerateNextRoundAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var tournamentId = request.ReadTournamentId();
        if (tournamentId <= 0) return InvalidTournamentId();

        var snapshot = await _progression.GenerateNextRoundAsync(tournamentId, cancellationToken);
        return await ChangedAsync(
            snapshot,
            snapshot.Tournament.Status switch
            {
                TournamentStatusValues.TopCut => TournamentChangeTypeValues.TopCutStarted,
                TournamentStatusValues.Completed => TournamentChangeTypeValues.TournamentCompleted,
                _ => TournamentChangeTypeValues.RoundGenerated
            },
            cancellationToken);
    }

    /// <summary>Queues any QuackStudio notifications for a saved change, then announces it.</summary>
    private async Task<SocketReply> ChangedAsync(
        TournamentSnapshot snapshot,
        string changeType,
        CancellationToken cancellationToken)
    {
        await _restOutbox.QueueSnapshotAsync(snapshot, cancellationToken);
        return SocketReply.State(snapshot, changeType);
    }

    private static SocketReply InvalidTournamentId() =>
        SocketReply.Error("INVALID_TOURNAMENT_ID", "Tournament ID must be a positive integer.");
}
