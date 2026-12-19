# Initial Release Preparation

## Implemented in this patch

- Moved the ACTIVE / INACTIVE player status toggle group to the right edge of its row.
- Added root `Version.txt`, initialized to `0.1.0`.
- Added `server-version` as an unsolicited WebSocket message sent immediately after each client connects.
- Added a settings gear immediately to the right of the WebSocket status in the title bar.
- Added disabled DARK/LIGHT theme controls (DARK is visibly selected), disabled CONFIGURE DATABASE, and a read-only version line.
- Added browser auto-open, console startup instructions, and the configurable `OpenBrowser` setting.
- Set the published apphost/assembly name to `BeybladeTournamentManager` (Windows output is `BeybladeTournamentManager.exe`).
- Added publish inclusion for `Version.txt` and the Angular `www/browser` output.
- Added a patch-version increment script, Jenkins pipeline for six RIDs, `RELEASE.md`, and `PLANNED_FEATURES.MD`.

## Version behavior

The first build uses `Version.txt` as checked in (`0.1.0`). After the six packages are built successfully, Jenkins creates tag `v0.1.0`, increments `Version.txt` to `0.1.1`, commits that next version, and pushes the commit and tag. The next successful build will therefore be `0.1.1`.

## Before running Jenkins

- Use a Linux agent with Node 22.22.3+, .NET 10, Git, `zip`, and `tar`.
- Set its label to `linux && node22 && dotnet10`.
- Add Jenkins username/password credential `github-write-token` containing a GitHub fine-grained token with repository Contents read/write access.
- Ensure the Jenkins checkout identity can push to the release branch.
- Update `client/package-lock.json` by running `npm install --legacy-peer-deps` after applying this patch. The package manifest now declares `@angular/localize`; the existing uploaded lockfile did not yet contain that direct dependency.

## Verification limitations

The socket TypeScript contract generator ran successfully and the JSON/XML files parsed. Full Angular and .NET builds were not run here: Node 22.16.0 is below this Angular project's declared minimum (22.22.3), the npm registry operation timed out, and the .NET SDK is unavailable in this environment.
