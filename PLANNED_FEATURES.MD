# Planned Features

This document tracks intentionally deferred functionality for Beyblade Tournament Manager.

## Application settings

- **Configure database:** The settings menu contains a disabled placeholder. Future work should let an operator configure an existing supported SQL database, validate connectivity, and safely migrate or initialize the schema.

## Access

- **PIN for the REST integration:** `POST /CreateTournament` and `GET /api/tournaments/{id}` work without the operator PIN, so that existing integrations keep working. Add a shared key that both sides know.
- **HTTPS:** The PIN and login travel over plain HTTP on the local network. Use a trusted Wi-Fi network.

## Release and distribution

- **Automated GitHub Releases:** The Jenkins pipeline currently builds and archives all six platform packages. Add authenticated GitHub Release creation and upload of the generated packages after release signing and smoke tests are established.
- **Code signing and notarization:** Sign Windows executables and installers; sign and notarize macOS applications so users receive fewer operating-system security warnings.
- **Installers and application lifecycle:** Consider Windows installer/MSIX, macOS DMG, and Linux AppImage/deb/rpm packaging, including clean shutdown and persistent user-data locations.
- **Release notes:** Generate release notes from changes since the previous version tag.

## Database and data portability

- **Database configuration UI:** Support selecting/configuring a database connection without exposing credentials in client-side code.
- **Photos in backups:** Backups hold the database only. Profile pictures in `uploads/` have to be copied separately.
