# Elevated Windows acceptance fixture

Run this only in a disposable Windows VM as administrator. It creates harmless
text files in a unique temporary directory; it never executes those files,
launches NetCat, changes settings/routes/DNS, or uses real VPN credentials.

Publish `NetCat.TrustProbe.csproj` for `win-x64`, self-contained, then run the
resulting `NetCat.AuditHarness.exe` through PowerShell Direct. Preserve its JSON
output. For each of four module types, PASS requires `ForgedAccepted=false`,
`ForgedInstalled=false`, `ApprovedAccepted=true`, `ApprovedInstalled=true`.
Self-update admission requires `UnsignedAppRejectedBeforeStaging=true` and
`UpdateNetworkRequests=0`. The loopback proxy never forwards to the Internet.

The temporary fixture directory is removed in `finally`. Production module
trust, installation and update-preparation APIs are exercised without mocks.
This is separate from the unprivileged xUnit suite because its security boundary
requires an actual elevated Windows token. Do not mark it verified from xUnit
alone. See `artifacts/Final-Code-Audit-2026-10-04` for RED and repaired evidence.
