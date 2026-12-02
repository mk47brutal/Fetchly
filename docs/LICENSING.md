# Fetchly licensing

Fetchly uses an offline license model and does not require an account or telemetry.

## Trial

A fresh installation gets a 14-day trial. The first-seen and last-seen timestamps are stored in a Windows DPAPI-protected file under the Fetchly local application data directory. A significant backwards clock movement locks downloads until the system clock is corrected or a valid license is activated.

Offline trial enforcement cannot be made perfectly tamper-proof against a local administrator; the DPAPI record is intended to make casual reset/tampering substantially harder without adding a server or telemetry dependency.

## License format

Licenses are signed with RSA-PSS/SHA-256 and have the form:

`FCL1.<payload>.<signature>`

The application contains only the public verification key. The private signing key must remain offline and must never be committed to Git.

## Issuing keys

The solution includes `tools/Fetchly.LicenseIssuer`, an offline console tool.

1. Run `Fetchly.LicenseIssuer --init-keys` on a trusted machine.
2. Keep `fetchly-license-private.pem` offline and backed up securely.
3. The generated public key is the value embedded in `LicenseService`.
4. Issue a 30-day key with `--customer "Customer Name" --days 30`.
5. Issue a perpetual key with `--days 0`.

Do not ship or commit the private PEM.

## Enforcement

The license gate is in `DownloadManagerService.AddAsync`, so UI, tray, and browser/native-host download paths share the same enforcement point. Native IPC returns `license_required` when a browser download is blocked, and the extension has a human-readable message for that error.

The desktop app exposes a License button and opens the activation window automatically when the app starts in a locked state.