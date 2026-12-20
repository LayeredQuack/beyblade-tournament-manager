# Beyblade Tournament Manager REST integration API

## Contract ownership

The REST payloads are defined in `server/BeybladeStream.Contracts`, a standalone .NET project included in the Beyblade Tournament Manager repository. It is intentionally separate from the application internals so third-party tool authors can reference or package the same API definitions. QuackStudio is one separate proprietary integration and is not included in this repository. The contracts describe the public wire format, not either application's internal models:

- Beyblade Tournament Manager owns its bracket, match results, tournament lifecycle, and the REST API it exposes.
- `BeybladeStream.Contracts` owns the versioned REST wire contracts and is available to developers building their own tools for Beyblade Tournament Manager.
- A receiving integration owns its own application-specific data, such as viewer accounts or rewards.

Keep application-specific database and UI models out of the contracts project. When a REST payload changes, update the contracts project and increment its package version. The Tournament Manager server and any external integrations should adopt the matching contract version. External tools can reference the project directly or consume its NuGet package. Private integrations can consume the same contract definitions without being distributed with this repository. Do not copy/paste the request records into another application.

To build the shared package from this repository:

```bash
dotnet pack server/BeybladeStream.Contracts/BeybladeStream.Contracts.csproj -c Release -o ./artifacts/packages
```

External tools can reference the resulting `BeybladeStream.Contracts` package instead of maintaining duplicate REST request records. For a local development feed, add `./artifacts/packages` as a NuGet source and add this package reference to the integration server project:

```xml
<PackageReference Include="BeybladeStream.Contracts" Version="1.0.0" />
```

For regular use, publish the package to a private NuGet feed and bump its package version whenever a wire contract changes. Keep each application's database and UI models local; only HTTP request/response records belong in the shared package.

## REST endpoints

| Direction | Method and URI | Purpose |
|---|---|---|
| External tool → Tournament Manager | `POST /CreateTournament` | Create a REST-linked single-elimination tournament |
| Tournament Manager → REST target | `POST /roundWinners` | Publish round/champion winners |
| Tournament Manager → REST target | `POST /api/tournament/matchups` | Publish the available-matchup snapshot |

The host and port are configuration, not part of the route. Tournament Manager listens on port `5001` by default. Its outbound REST TARGET defaults to `localhost:9001`; configure the receiving integration service to listen at that address or change the target in `appsettings.json`/the SETTINGS modal.

## 1. Create a tournament

An external tool sends:

```http
POST http://<tournament-manager-host>:5001/CreateTournament
Content-Type: application/json
```

```json
{
  "externalTournamentId": "quackstudio-event-2026-12-20-001",
  "name": "Stream Top Cut",
  "players": [
    {
      "username": "BladeFan",
      "platform": "twitch",
      "combo": "Wizard Rod 5-70 Ball"
    },
    {
      "username": "SpinMaster",
      "platform": "youtube",
      "combo": "Dran Sword 3-60 F"
    }
  ],
  "includeThirdPlaceMatch": false
}
```

- `externalTournamentId` is required and is the idempotency key. Repeating the same ID returns the existing tournament rather than creating a duplicate.
- `players` requires at least two entrants. The pair `(platform, username)` must be unique in the request.
- The tournament is created directly as single elimination; there is no Swiss phase.
- Tournament Manager stores the original platform, username, and combo with each tournament entry. Its visible display name is `username-platform`.
- Tournaments created through this endpoint persist `shouldPostRestUpdates = true`.

Successful response (`201 Created`, or `200 OK` for an existing external ID):

```json
{
  "externalTournamentId": "quackstudio-event-2026-12-20-001",
  "tournamentId": 123,
  "name": "Stream Top Cut",
  "playerCount": 2,
  "shouldPostRestUpdates": true,
  "alreadyExists": false
}
```

Manual tournaments created inside Tournament Manager have `shouldPostRestUpdates = false` and do not send outbound REST updates.

## 2. Post round winners

After a complete Top Cut round, Tournament Manager sends:

```http
POST http://<rest-target-host>:9001/roundWinners
Content-Type: application/json
```

```json
{
  "eventId": "9dc30c8b-a31e-42f1-9bd1-94801bd2c7c2",
  "tier": "top16",
  "winners": [
    { "username": "BladeFan", "platform": "twitch" },
    { "username": "SpinMaster", "platform": "youtube" }
  ]
}
```

Allowed `tier` values are `top16`, `top8`, `top4`, and `champion`. Each winner is identified by the exact platform + username recorded at tournament creation. `eventId` must be a GUID. Tournament Manager derives a stable GUID from tournament ID + Top Cut round so outbox regeneration and HTTP retries deduplicate correctly.

## 3. Post available matchups

Tournament Manager sends a complete snapshot of upcoming, unplayed Top Cut matches:

```http
POST http://<rest-target-host>:9001/api/tournament/matchups
Content-Type: application/json
```

```json
{
  "tournamentId": "123",
  "matchups": [
    {
      "matchupId": "btm-123-match-456",
      "position": 0,
      "roundName": "Top 16",
      "playerOne": {
        "username": "BladeFan",
        "platform": "twitch",
        "combo": "Wizard Rod 5-70 Ball"
      },
      "playerTwo": {
        "username": "SpinMaster",
        "platform": "youtube",
        "combo": "Dran Sword 3-60 F"
      }
    }
  ]
}
```

This is a replacement snapshot, not an incremental add. An empty `matchups` array tells the receiving integration that no unplayed matches are currently available. Stable `matchupId` values let the receiving integration remember which matches have already been started. A receiving integration may have one active matchup dropdown, so Tournament Manager publishes snapshots only for the newest REST-created tournament; late updates from an older REST tournament cannot replace the newer tournament's choices.

## Delivery behavior

Tournament Manager persists outbound notifications in the SQLite `rest_notification_outbox` table before sending. A background dispatcher retries failed requests with exponential backoff. The outbox is at-least-once delivery, so receiving services should keep `eventId`/`matchupId` handling idempotent. The server reads its default REST TARGET from `RestTarget:Ip` and `RestTarget:Port` in `server/BeybladeTournamentServer/appsettings.json` (default `localhost:9001`). ASP.NET Core environment variables `RestTarget__Ip` and `RestTarget__Port` can override those values. On WebSocket connection the server sends the effective configured target to the client. A value explicitly saved in the browser SETTINGS modal is stored in local storage and overrides the server default for that browser; the client syncs that override to the running server. Browser overrides are runtime settings and do not write back to appsettings.json.

## REST target setting

In the top-right cog menu, choose **SETTINGS** and enter the REST target host and HTTP port. Do not include `http://`, a path, or a trailing slash—only the host/IP and port. The default is `localhost : 9001`. The same defaults are configured under `RestTarget` in `server/BeybladeTournamentServer/appsettings.json`:

```json
"RestTarget": {
  "Ip": "localhost",
  "Port": 9001
}
```

## Network safety

These REST endpoints currently have no authentication. Keep both services on a trusted local network or loopback while developing. Before exposing the server or a receiving integration to the public internet, add shared API-key authentication, HTTPS, and request-size/rate limits. Configure the IP address that is reachable from the *other server*, not necessarily `localhost`.
