using BeybladeStream.Contracts;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;

namespace BeybladeTournamentServer.Integration;

/// <summary>HTTP endpoints QuackStudio calls.</summary>
public static class TournamentRestEndpoints
{
    public static void MapTournamentRest(this WebApplication app)
    {
        app.MapPost("/CreateTournament", CreateAsync);

        // Read-back endpoint referenced by the 201 response from CreateTournament.
        app.MapGet("/api/tournaments/{tournamentId:long}", GetAsync);
    }

    private static async Task<IResult> GetAsync(
        long tournamentId,
        TournamentQueryService query,
        CancellationToken cancellationToken)
    {
        if (tournamentId <= 0) return Rejected("Tournament ID must be a positive integer.");

        var snapshot = await query.GetTournamentAsync(tournamentId, cancellationToken);
        return snapshot is null ? Results.NotFound() : Results.Ok(snapshot);
    }

    /// <summary>Creates a direct single-elimination tournament, or returns the one already made for this external ID.</summary>
    private static async Task<IResult> CreateAsync(
        CreateTournamentRequest request,
        TournamentLifecycleService lifecycle,
        TournamentQueryService query,
        TournamentRestOutboxService restOutbox,
        TournamentBroadcaster broadcaster,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ExternalTournamentId))
        {
            return Rejected("externalTournamentId is required.");
        }

        var externalId = request.ExternalTournamentId.Trim();
        try
        {
            if (await lifecycle.FindByExternalTournamentIdAsync(externalId, cancellationToken) is { } existingId)
            {
                var existing = await query.GetTournamentAsync(existingId, cancellationToken);
                if (existing is null)
                {
                    return Results.Conflict(new
                    {
                        message = "The external tournament ID is already associated with a missing tournament."
                    });
                }

                // An idempotent retry also repairs any notifications that were not
                // queued before a previous process interruption.
                await restOutbox.QueueSnapshotAsync(existing, cancellationToken);

                return Results.Ok(new CreateTournamentResponse(
                    externalId,
                    existing.Tournament.Id,
                    existing.Tournament.Name,
                    existing.Tournament.PlayerCount,
                    existing.Tournament.ShouldPostRestUpdates,
                    AlreadyExists: true));
            }

            var created = await lifecycle.CreateTournamentFromRestAsync(request, cancellationToken);
            var snapshot = await query.GetTournamentAsync(created.TournamentId, cancellationToken);
            if (snapshot is null)
            {
                return Results.Problem("Tournament was created but its state could not be loaded.");
            }

            await restOutbox.QueueSnapshotAsync(snapshot, cancellationToken);
            await broadcaster.AnnounceAsync(
                new TournamentChange(TournamentChangeTypeValues.TournamentCreated, snapshot),
                cancellationToken: cancellationToken);

            return Results.Created(
                $"/api/tournaments/{created.TournamentId}",
                new CreateTournamentResponse(
                    externalId,
                    created.TournamentId,
                    created.TournamentName,
                    created.PlayerCount,
                    ShouldPostRestUpdates: true,
                    AlreadyExists: false));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Rejected(ex.Message);
        }
    }

    private static IResult Rejected(string message) => Results.BadRequest(new { message });
}
