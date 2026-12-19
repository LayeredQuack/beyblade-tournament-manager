# Planned Features

This document tracks intentionally deferred functionality for Beyblade Tournament Manager.

## Application settings

- **Light theme:** The settings menu currently displays DARK as the default and keeps the LIGHT/DARK controls disabled. Implement a real theme preference, persistence, and complete component styling in a later release.
- **Configure database:** The settings menu contains a disabled placeholder. Future work should let an operator configure an existing supported SQL database, validate connectivity, and safely migrate or initialize the schema.

## Release and distribution

- **Automated GitHub Releases:** The Jenkins pipeline currently builds and archives all six platform packages. Add authenticated GitHub Release creation and upload of the generated packages after release signing and smoke tests are established.
- **Code signing and notarization:** Sign Windows executables and installers; sign and notarize macOS applications so users receive fewer operating-system security warnings.
- **Installers and application lifecycle:** Consider Windows installer/MSIX, macOS DMG, and Linux AppImage/deb/rpm packaging, including clean shutdown and persistent user-data locations.
- **Release notes:** Generate release notes from changes since the previous version tag.

## Database and data portability

- **Database configuration UI:** Support selecting/configuring a database connection without exposing credentials in client-side code.
- **Backup and restore:** Provide operator-friendly database backup and restore workflows before supporting external database configuration.
