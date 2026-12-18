using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Services;

public sealed class TournamentStoreService
{
    private readonly TournamentQueryService _queryService;
    private readonly TournamentLifecycleService _lifecycleService;
    private readonly MatchResultService _matchResultService;
    private readonly RoundProgressionService _roundProgressionService;

    public TournamentStoreService(
        TournamentQueryService queryService,
        TournamentLifecycleService lifecycleService,
        MatchResultService matchResultService,
        RoundProgressionService roundProgressionService)
    {
        _queryService = queryService;
        _lifecycleService = lifecycleService;
        _matchResultService = matchResultService;
        _roundProgressionService = roundProgressionService;
    }

    public Task<IReadOnlyList<TournamentSnapshot>> GetActiveTournamentsAsync(
        CancellationToken cancellationToken = default) =>
        _queryService.GetActiveTournamentsAsync(cancellationToken);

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

    public Task<TournamentSnapshot> GenerateNextRoundAsync(
        long tournamentId,
        CancellationToken cancellationToken = default) =>
        _roundProgressionService.GenerateNextRoundAsync(tournamentId, cancellationToken);
}