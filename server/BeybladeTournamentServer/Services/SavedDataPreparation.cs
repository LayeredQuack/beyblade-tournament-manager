using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Integration;

namespace BeybladeTournamentServer.Services;

/// <summary>Brings the database up to date. Runs when the server starts and after a backup is restored.</summary>
public sealed class SavedDataPreparation(
    DatabaseInitializer initializer,
    TournamentDbAccess db,
    TournamentQueryService query,
    TournamentRestOutboxService restOutbox)
{
    public async Task PrepareAsync(CancellationToken cancellationToken = default)
    {
        await initializer.InitializeAsync(cancellationToken);
        await using (var connection = await db.OpenConnectionAsync(cancellationToken))
        {
            await StadiumAssigner.AssignAllAsync(connection, cancellationToken);
        }

        // Rebuild any missing REST notifications from persisted REST-linked tournament state.
        foreach (var tournament in await query.GetRestLinkedTournamentsAsync(cancellationToken))
        {
            await restOutbox.QueueSnapshotAsync(tournament, cancellationToken);
        }
    }
}
