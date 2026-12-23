using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentStoreService
{
    private readonly TournamentQueryService _queryService;
    private readonly TournamentLifecycleService _lifecycleService;
    private readonly MatchResultService _matchResultService;
    private readonly RoundProgressionService _roundProgressionService;
    private readonly TournamentEditService _editService;
    private readonly MatchBeybladesService _matchBeybladesService;

    public TournamentStoreService(
        TournamentQueryService queryService,
        TournamentLifecycleService lifecycleService,
        MatchResultService matchResultService,
        RoundProgressionService roundProgressionService,
        TournamentEditService editService,
        MatchBeybladesService matchBeybladesService)
    {
        _queryService = queryService;
        _lifecycleService = lifecycleService;
        _matchResultService = matchResultService;
        _roundProgressionService = roundProgressionService;
        _editService = editService;
        _matchBeybladesService = matchBeybladesService;
    }

    public Task<IReadOnlyList<TournamentSnapshot>> GetActiveTournamentsAsync(
        CancellationToken cancellationToken = default) =>
        _queryService.GetActiveTournamentsAsync(cancellationToken);

    public Task<PastTournamentsLoadedResponsePayload> GetPastTournamentsAsync(
        GetPastTournamentsRequestPayload? request,
        CancellationToken cancellationToken = default) =>
        _queryService.GetPastTournamentsAsync(request, cancellationToken);

    public Task<NextMatchLoadedResponsePayload> GetNextMatchAsync(
        long tournamentId,
        CancellationToken cancellationToken = default) =>
        _queryService.GetNextMatchAsync(tournamentId, cancellationToken);

    public Task<TournamentSnapshot?> GetTournamentAsync(
        long tournamentId,
        CancellationToken cancellationToken = default) =>
        _queryService.GetTournamentAsync(tournamentId, cancellationToken);

    public Task<CreatedTournamentResult> CreateTournamentAsync(
        StartTournamentRequestPayload request,
        CancellationToken cancellationToken = default) =>
        _lifecycleService.CreateTournamentAsync(request, cancellationToken);

    public Task<TournamentSnapshot> RecordMatchResultAsync(
        RecordMatchResultRequestPayload request,
        CancellationToken cancellationToken = default) =>
        _matchResultService.RecordMatchResultAsync(request, cancellationToken);

    public Task<TournamentSnapshot> UpdateMatchBeybladesAsync(
        UpdateMatchBeybladesRequestPayload request,
        CancellationToken cancellationToken = default) =>
        _matchBeybladesService.UpdateAsync(request, cancellationToken);

    public Task<TournamentSnapshot> GenerateNextRoundAsync(
        long tournamentId,
        CancellationToken cancellationToken = default) =>
        _roundProgressionService.GenerateNextRoundAsync(tournamentId, cancellationToken);

    public Task<TournamentSnapshot> UpdateTournamentAsync(
        UpdateTournamentRequestPayload request,
        CancellationToken cancellationToken = default) =>
        _editService.UpdateTournamentAsync(request, cancellationToken);

    public Task<TournamentSnapshot> DropTournamentPlayerAsync(
        DropTournamentPlayerRequestPayload request,
        CancellationToken cancellationToken = default) =>
        _editService.DropPlayerAsync(request, cancellationToken);

    public Task<TournamentSnapshot> SwapTournamentPlayerAsync(
        SwapTournamentPlayerRequestPayload request,
        CancellationToken cancellationToken = default) =>
        _editService.SwapPlayerAsync(request, cancellationToken);
}