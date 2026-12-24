using BeybladeTournamentServer.Access;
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
    private readonly ChangeLogService _changeLog;
    private readonly TournamentChangeRecorder _recorder;
    private readonly OperatorAccess _access;

    public TournamentMessages(
        TournamentQueryService query,
        TournamentLifecycleService lifecycle,
        MatchResultService matchResults,
        MatchBeybladesService matchBeyblades,
        RoundProgressionService progression,
        TournamentEditService edits,
        TournamentRestOutboxService restOutbox,
        ChangeLogService changeLog,
        TournamentChangeRecorder recorder,
        OperatorAccess access)
    {
        _query = query;
        _lifecycle = lifecycle;
        _matchResults = matchResults;
        _matchBeyblades = matchBeyblades;
        _progression = progression;
        _edits = edits;
        _restOutbox = restOutbox;
        _changeLog = changeLog;
        _recorder = recorder;
        _access = access;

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
            [SocketMessageTypes.GenerateNextRound] = GenerateNextRoundAsync,
            [SocketMessageTypes.GetTournamentChanges] = GetChangesAsync,
            [SocketMessageTypes.UndoTournamentChange] = UndoAsync
        };
    }

    public IReadOnlyDictionary<string, SocketMessageHandler> Handlers { get; }

    public IReadOnlySet<string> PublicMessages { get; } = new HashSet<string>
    {
        SocketMessageTypes.GetActiveTournaments,
        SocketMessageTypes.GetPastTournaments,
        SocketMessageTypes.GetTournament,
        SocketMessageTypes.GetNextMatch
    };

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
        var snapshot = (await _query.GetTournamentAsync(created.TournamentId, cancellationToken))!;
        await _recorder.RecordStartAsync(snapshot, OperatorName(request), cancellationToken);

        return new SocketReply(
            SocketMessageTypes.TournamentCreated,
            created,
            new TournamentChange(TournamentChangeTypeValues.TournamentCreated, snapshot));
    }

    private async Task<SocketReply> UpdateAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<UpdateTournamentRequestPayload>();
        var snapshot = await _recorder.RunAsync(
            payload.TournamentId,
            OperatorName(request),
            () => _edits.UpdateTournamentAsync(payload, cancellationToken),
            ChangeDescriptions.Settings,
            cancellationToken);
        return await ChangedAsync(snapshot, TournamentChangeTypeValues.TournamentUpdated, cancellationToken);
    }

    private async Task<SocketReply> DropPlayerAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<DropTournamentPlayerRequestPayload>();
        var snapshot = await _recorder.RunAsync(
            payload.TournamentId,
            OperatorName(request),
            () => _edits.DropPlayerAsync(payload, cancellationToken),
            (_, after) => ChangeDescriptions.Dropped(after, payload.EntryId),
            cancellationToken);
        return await ChangedAsync(snapshot, TournamentChangeTypeValues.PlayerDropped, cancellationToken);
    }

    private async Task<SocketReply> SwapPlayerAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<SwapTournamentPlayerRequestPayload>();
        var snapshot = await _recorder.RunAsync(
            payload.TournamentId,
            OperatorName(request),
            () => _edits.SwapPlayerAsync(payload, cancellationToken),
            (before, after) => ChangeDescriptions.Swapped(before, after, payload.EntryId),
            cancellationToken);
        return await ChangedAsync(snapshot, TournamentChangeTypeValues.PlayerSwapped, cancellationToken);
    }

    private async Task<SocketReply> RecordMatchResultAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<RecordMatchResultRequestPayload>();
        var snapshot = await _recorder.RunAsync(
            payload.TournamentId,
            OperatorName(request),
            () => _matchResults.RecordMatchResultAsync(payload, cancellationToken),
            (before, after) => ChangeDescriptions.Result(before, after, payload.MatchId),
            cancellationToken);
        return await ChangedAsync(
            snapshot,
            snapshot.Tournament.Status == TournamentStatusValues.Completed
                ? TournamentChangeTypeValues.TournamentCompleted
                : TournamentChangeTypeValues.MatchResultRecorded,
            cancellationToken);
    }

    /// <summary>QuackStudio is never told about combos, so nothing is queued for it here.</summary>
    private async Task<SocketReply> UpdateMatchBeybladesAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<UpdateMatchBeybladesRequestPayload>();
        var snapshot = await _recorder.RunAsync(
            payload.TournamentId,
            OperatorName(request),
            () => _matchBeyblades.UpdateAsync(payload, cancellationToken),
            (_, after) => ChangeDescriptions.Combo(after, payload.MatchId, payload.EntryId),
            cancellationToken);
        return SocketReply.State(snapshot, TournamentChangeTypeValues.MatchBeybladesUpdated);
    }

    private async Task<SocketReply> GenerateNextRoundAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var tournamentId = request.ReadTournamentId();
        if (tournamentId <= 0) return InvalidTournamentId();

        var snapshot = await _recorder.RunAsync(
            tournamentId,
            OperatorName(request),
            () => _progression.GenerateNextRoundAsync(tournamentId, cancellationToken),
            (_, _) => "Moved on to the next round",
            cancellationToken);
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

    private async Task<SocketReply> GetChangesAsync(SocketRequest request, CancellationToken cancellationToken) =>
        new(
            SocketMessageTypes.TournamentChangesLoaded,
            await _changeLog.GetAsync(request.Read<GetTournamentChangesRequestPayload>().TournamentId, cancellationToken));

    private async Task<SocketReply> UndoAsync(SocketRequest request, CancellationToken cancellationToken)
    {
        var payload = request.Read<UndoTournamentChangeRequestPayload>();
        var snapshot = await _recorder.UndoAsync(
            payload.TournamentId, payload.ChangeId, OperatorName(request), cancellationToken);
        return await ChangedAsync(snapshot, TournamentChangeTypeValues.ChangeUndone, cancellationToken);
    }

    private string OperatorName(SocketRequest request) =>
        _access.FindOperator(request.Client.OperatorToken) ?? "Operator";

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
