using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Integration;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.TournamentLogic;

namespace BeybladeTournamentServer.Hosting;

public static class TournamentServices
{
    /// <summary>Everything needed to run tournaments, except what talks to the network by itself.</summary>
    public static IServiceCollection AddTournamentServices(this IServiceCollection services) =>
        services
            // Tournament rules
            .AddSingleton<TournamentFormatPlanner>()
            .AddSingleton<SwissPairingEngine>()
            .AddSingleton<SingleEliminationBracketEngine>()
            .AddSingleton<TournamentProgression>()
            // Saved data
            .AddSingleton<SavedDataLocation>()
            .AddSingleton<DatabaseInitializer>()
            .AddSingleton<SavedDataPreparation>()
            .AddSingleton<TournamentDbAccess>()
            .AddSingleton<BackupService>()
            .AddSingleton<ChangeLogService>()
            .AddSingleton<TournamentChangeRecorder>()
            // Tournaments and players
            .AddSingleton<TournamentQueryService>()
            .AddSingleton<TournamentLifecycleService>()
            .AddSingleton<MatchResultService>()
            .AddSingleton<MatchBeybladesService>()
            .AddSingleton<RoundProgressionService>()
            .AddSingleton<TournamentEditService>()
            .AddSingleton<PlayerDirectoryService>()
            .AddSingleton<BladerProfileService>()
            .AddSingleton<ProfilePictureStorage>()
            .AddSingleton(provider => new OperatorAccess(
                provider.GetRequiredService<SavedDataLocation>().OperatorFile, TimeProvider.System))
            // Live updates and QuackStudio
            .AddTournamentSocket()
            .AddSingleton<RestTargetSettingsService>()
            .AddSingleton<TournamentRestOutboxService>();
}
