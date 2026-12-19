# Release Build and Distribution

## Versioning

`Version.txt` is the canonical server version. The server reads it at startup and sends a `server-version` WebSocket message to each connected client. The initial release is `0.1.0`.

The Jenkins pipeline builds the version currently in `Version.txt`, then increments only the patch component and commits that next version for the following build (`0.1.0` build -> `Version.txt` becomes `0.1.1`). It tags the source used for the build as `vX.Y.Z`. Jenkins is configured to use a username/password credential named `github-write-token`; use a GitHub fine-grained token with Contents: Read and write permission for this repository.

Do not run the release job concurrently. The Jenkinsfile disables concurrent builds.

## Jenkins requirements

The current Jenkinsfile expects a Linux build agent with:

- Git
- Node.js 22.22.3 or newer within the Node 22 line, and npm
- .NET 10 SDK
- `zip` and `tar`
- Network access to npm and NuGet package feeds

The pipeline deliberately builds in this order: C# server first (which regenerates `client/src/generated/socket-message/index.ts` from the authoritative C# socket contracts), Angular client second (so it compiles against those fresh contracts), and then six self-contained .NET publishes. The six publish steps pass `-p:SkipTypeGen=true` so they do not rerun the generator after the client has compiled. A single Linux agent cross-publishes six self-contained .NET builds: Windows x64/ARM64, Linux x64/ARM64, and macOS x64/ARM64. It does not require six separate physical build machines. macOS signing/notarization and native platform smoke tests are not included yet.

Configure the Jenkins agent label as `linux && node22 && dotnet10`, configure the GitHub write credential `github-write-token`, and create a Pipeline job pointing at this repository's `Jenkinsfile`. Set the `RELEASE_BRANCH` build parameter to the branch that should receive the next `Version.txt` increment (normally `main`).

The build outputs are archived in Jenkins under `dist/releases/`:

- Windows: `.zip` containing `BeybladeTournamentManager.exe` and supporting files.
- Linux/macOS: `.tar.gz` containing the platform-native `BeybladeTournamentManager` executable and supporting files.

Each package includes the Angular client and `Version.txt`. On launch, the server prints the local URL and attempts to open the default browser. If automatic opening is unavailable, the user can manually visit the displayed localhost URL.

## GitHub Releases (free)

GitHub Releases are available at no additional charge for public repositories and are also available for private repositories within GitHub's plan limits. A release is associated with a Git tag and can host downloadable binary assets. The repository does not need to be public for you to create a release, but public releases are easiest for anyone to download.

After a successful Jenkins build:

1. Open the repository on GitHub.
2. Select **Releases** and choose **Draft a new release**.
3. Select the tag Jenkins created (`vX.Y.Z`).
4. Add a title such as `Beyblade Tournament Manager X.Y.Z` and release notes.
5. Upload all six archives from Jenkins' archived artifacts.
6. Publish the release.

You can also build on your own computer and upload the resulting archives manually. Jenkins is optional; it automates repeatable builds. GitHub hosts the releases and downloads for free within its applicable limits.

## Do I need to pay for a build server?

No. Jenkins is free and open source. You can run it on your existing Linux machine, a spare PC, or a self-hosted server. That machine must be powered on and reachable when builds run. A cloud VM is optional and may cost money. GitHub Actions is another option and provides included usage quotas; public repositories generally have generous/free hosted-runner availability, while private repositories are subject to plan quotas.

For this project, a local Linux machine with Node 22 and .NET 10 is sufficient for the initial cross-platform publish pipeline. Expect to add native testing and code signing later, especially for macOS and Windows distribution.

## First release

The tracked `Version.txt` starts at `0.1.0`. The first Jenkins build is therefore `0.1.0`; after successful publishing Jenkins advances the tracked file to `0.1.1` for the next build. Each subsequent successful build increments the patch number once.
