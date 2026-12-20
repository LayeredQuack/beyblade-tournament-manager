# BeybladeStream.Contracts

This project contains the versioned HTTP request and response records used by
Beyblade Tournament Manager's REST integration API.

It is intentionally independent of the tournament server, database, and UI so
third-party tools can reference the same wire-format definitions when creating
tournaments or consuming tournament notifications. `TournamentEntrant.Combo`
retains the complete submitted combo; the optional `DisplayName` is the blade
name shown for that tournament entry.

## Build a NuGet package

From the repository root:

```bash
dotnet pack server/BeybladeStream.Contracts/BeybladeStream.Contracts.csproj \
  -c Release -o ./artifacts/packages
```

Consumers can either reference this project directly or install the generated
`BeybladeStream.Contracts` package from a NuGet feed. Increment the package
version when a REST wire contract changes. This contract update is version `1.1.0`.

Do not place internal database entities, Angular view models, or application
services in this project. Only public REST payloads belong here.
