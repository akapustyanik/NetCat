# Candidate31 security checkpoint (local only)

Scope: .NET 8 servicing, profile/subscription security, privileged executable trust. OpenVPN 2.6.22/Wintun routing stays on the frozen Candidate30 implementation. No new OpenVPN runtime or driver is installed by this work.

## Runtime and reproducible build

`global.json` selects SDK 8.0.425. `RuntimeFrameworkVersion` is 8.0.31 for framework-dependent tests and self-contained publication. This is a .NET 8 servicing change, not .NET 10 migration. The SDK ZIP was fetched from Microsoft's release metadata and its SHA512 verified before extraction into the excluded local test directory. The global SDK installation was not changed.

Use the isolated SDK in this environment:

```powershell
$taskDotnet = Join-Path $env:LOCALAPPDATA 'NetCat-Test/dotnet-8.0.425/dotnet.exe'
$env:DOTNET_ROOT = Split-Path $taskDotnet
$env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
& $taskDotnet clean NetCat.sln -c Release -warnaserror
& $taskDotnet restore NetCat.sln --force --no-cache -warnaserror
& $taskDotnet build NetCat.sln -c Release --no-restore -warnaserror
& $taskDotnet test tests/NetCat.Tests/NetCat.Tests.csproj -c Release --no-build --no-restore
```

Source: [Microsoft .NET 8 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/8.0), checked 2026-09-28. Local metadata/hash evidence is `artifacts/Candidate31-security/dotnet-servicing-source.json`.

## Profile authentication

New UI/import-service OpenVPN imports require active `remote-cert-tls server`, a nonempty supported `verify-x509-name`, or SHA256 `peer-fingerprint`. Comments, inline certificate material, invalid fingerprints and overridden directives cannot provide this authorization. Arbitrary `tls-verify` scripts remain forbidden by the existing syntactic allowlist.

Generic parsing and runtime preparation of stored profiles remain compatible. Existing unsafe profiles acquire a computed security warning, rendered in the profile list; their original configuration is not rewritten. This is deliberately separate from the existing format-migration diagnostic. The UI previews TLS-disable warnings before importing new profiles.

## Subscription policy

HTTPS is mandatory by default. A per-subscription advanced checkbox explicitly enables insecure HTTP/local-network transport; save it before manual refresh. This flag never disables HTTPS certificate verification.

Each initial URL and redirect is checked: no user-info, unsupported scheme, HTTPS-to-HTTP downgrade, loopback, link-local, private destination or mixed public/private DNS results without that override. At most five redirects, 25 seconds total and 8 MiB of content. Production connections use the vetted IP list directly, preserving the URI hostname for platform TLS validation and avoiding a second DNS lookup. No system proxy is inherited. This applies to subscription retrieval only, not VPN routes or component downloads.

Automatic updates compare TLS validation policy by subscription/profile identity. A new insecure profile or secure-to-insecure change rejects the entire batch before mutation. Manual refresh may approve that exact batch in a default-No confirmation, retaining the existing settings-revision check. Timestamps and working profiles are unchanged on rejection. Insecure flags are shown as security warnings.

## Privileged spawn inventory

The process list below covers production `Process.Start`, `ProcessHost`, and native-load entry points. No user CLI/config setting can install a custom executable trust policy. The dependency injection interface exists for code-owned native test fixtures; production constructs the default verifier.

| Process / source | Privilege | Publisher / integrity policy before execution |
|---|---|---|
| sing-box main router, OpenVPN sidecar, probes and validation | Inherits NetCat | Existing embedded NetCat pins or NetCat Ed25519 component authorization; executable inventory and held SHA256-verified files |
| Xray core / validation | Inherits NetCat | Same existing component authorization/pins |
| OpenVPN 2.6.22 and its DLLs, native Wintun, bundled OpenSSL | Inherits NetCat / native load | Existing full executable/DLL/SYS pins, lease acquired before Wintun load; no driver/routing change |
| Zapret winws + strategy scripts + DLL/SYS | Inherits NetCat | New app-embedded inventory from hash-matched frozen Candidate30 package; all executable/script members checked before parsing BAT and before spawn |
| NetCat.Telegram.exe, Python DLL/ZIP/PYD/packages, tg-ws-proxy source | Inherits NetCat | Both directories form one acquired trust boundary; every non-receipt file must match embedded inventory; extra imports rejected |
| Telegram generated bootstrap/config | Loaded by verified Python | App-generated in private directory; administrators/SYSTEM-only when elevated; held write-denying handles; isolated Python `-I -B`; no secret on command line |
| Windows PowerShell, msiexec, schtasks | Inherits NetCat | Exact System32 allowlist, no PATH search or reparse paths; held file; valid Microsoft embedded OR catalog signature, including catalog membership |
| NetCat.Update.exe | Inherits NetCat | Private update stage, hash must equal current executable; held handle through spawn; authenticated PID-bound pipe, existing signed release checks |
| NetCat after signed update | Inherits helper | Same trusted Authenticode publisher as current helper; held restart image, no shell association |
| NetCat after interrupted update recovery | Inherits NetCat | Backup first verified against current signed publisher; restored image must match captured backup hash under held handle before restart; unsigned automatic restart blocked |
| Telegram link, modules folder, log/file association | User shell only when not elevated | Elevated invocation blocked; explicit user action copies path/link instead. Never execute arbitrary registered protocol/file handlers elevated |
| Other executable, relative path, script masquerading as EXE | None | Blocked before creation |

Windows Catalog support follows [Microsoft catalog hash API](https://learn.microsoft.com/en-us/windows/win32/api/mscat/nf-mscat-cryptcatadmincalchashfromfilehandle2). An embedded-signature-only first attempt failed on the real inbox PowerShell, which is catalog-signed; the failure is retained, and native catalog launch is covered by regression tests.

Reviewed runtimes hold directory handles denying rename as well as file handles denying modification. Elevated acquisition also protects directory ACLs before enumeration, preventing unprivileged planting of new Python imports after validation. Filesystem links are rejected. Adjacent `runtime.lock.json` cannot authorize replacement code. These controls assume an uncompromised running NetCat image and Windows administrator trust boundary; they do not defend against another administrator/kernel compromise.

## Reviewed signed package design: Zapret and Telegram

Implemented now: fail-closed execution of the exact reviewed bundled inventories. Standalone upstream Zapret/TG downloads/install/prepared-install cannot authorize new elevated code; their automatic update status is unsupported. A GitHub digest alone is not a publisher authorization. Updating an adjacent lock file cannot bypass embedded pins. The existing signed whole-NetCat update can deliver new reviewed inventories together with the new app.

Designed, **not implemented/published**: extend the separate NetCat component-signing channel, rather than trusting the upstream account:

1. Review upstream source, native dependencies, licenses, entry points, Python imports and package build provenance offline; record immutable upstream identity and SBOM in the reviewed release record.
2. Sign exact manifest bytes with the offline NetCat Ed25519 component key. Include schema/runtime API, architecture, version/monotonic revision, key identifier, archive SHA256, entry points and exhaustive relative-path SHA256 inventory. Reject extra files, missing files, duplicate/case-colliding/unsafe paths, links and incompatible versions.
3. Zapret's executable/scripts/driver inventory is a single package; separately mutable domain-list data is never an executable. Telegram must be an atomic composite of `tg-runtime` and `tg-ws-proxy`, not independently replaceable halves. Python ZIP, `_pth`, DLL/PYD, source/bytecode/package files all belong to its inventory.
4. Verify detached signature and archive hash before extraction into a private staging directory. Verify every member before any smoke process. Apply existing rollback/anti-downgrade journaling with atomic composite ownership. Defer updates while leased; no replace-while-running.
5. Persist the signed manifest, reverify its signature/inventory at every elevated spawn, and hold files/directories for process lifetime. Key rotation/revocation and signed compatible packages require a separately reviewed implementation and publisher release process.

No Ed25519 private key, production signing operation or public manifest is created here. Existing signed sing-box/Xray behavior is unchanged. Do not describe standalone Zapret/TG signed updates as delivered functionality.

## Test preservation and failure history

The authoritative baseline is the parsed Candidate30 final TRX (1102 distinct passed test names), not an earlier prose report. Compare every full run by name, including parameterized cases, and report baseline/new/removed/skipped/failed separately.

Preserved first failures:

| Evidence | Root cause | Resolution |
|---|---|---|
| profile-subscription-first build log | SDK 8 CS1998 in two pre-existing async-without-await fixtures | Return `Task.FromResult`; no assertion, timeout or scenario change |
| security-native-first.trx | Four harmless fake-winws lifecycle cases correctly rejected by new runtime pins | Explicit fixture-only policy verifies compiled probe hash and fixed BAT/package; actual child processes, ownership assertions and timeouts preserved |
| security-spawn-first.trx | System PowerShell is catalog-signed | Verify catalog member hash and Microsoft catalog signature; no signature bypass |
| candidate31-full-first.trx | Management-port collision fixture had deliberately nonexistent executable; new fail-closed trust rejected it before reaching collision | Existing code-only no-spawn/no-adapter hooks now throw if called; collision retry and all old assertions preserved, fixture strengthened |
| candidate31-full-first.trx | Separate existing sequential UDP case returned Winsock invalid-argument on the busy host (over 10,000 UDP endpoints owned by other processes) | Host network/processes untouched; exact root cause of this host-only Winsock error is not established; unchanged case is rerun in the isolated VM |
| candidate31-vm-full-first.trx; fixture-theme-red.trx | Candidate30 STA fixture created the shared WPF Application without loading Theme.xaml; later Candidate10 window tests depended on fixture execution order | Load the same real resource dictionary in that fixture; a new deterministic missing-Heading test fails before the fix and passes after it; production UI unchanged for this correction |

The first VM run was interrupted at 621 executed cases because PowerShell Direct's `ErrorActionPreference=Stop` treated native xUnit stderr as a terminating error. That is an aborted run, not 481 removed tests. The final runner collects native exit status without terminating on stderr and must execute the entire discovered suite. This runner correction does not turn failed test exit codes into success.

Candidate31 additions cover import authentication, legacy warnings, TLS downgrade approval/atomicity, unsafe subscription redirects, real TLS certificate rejection, native Python imports/isolation, tampered and extra runtime files, replacement leases, unknown executable blocking, system signature verification and unsigned restart rejection. Local evidence and final counts are in the handoff; failed TRXs are not overwritten.

## Verification limits

No host VPN, DNS, routes or NICs are stopped or changed. Native tests launch isolated helper/core processes and loopback sockets. Full VPN/Wintun/OpenVPN acceptance for the new .NET patch is a separate Windows VM gate; Candidate30's acceptance cannot be claimed as Candidate31 acceptance. UI affordances, catalog trust on other supported Windows builds, signed production self-update and runtime ACL behavior for a separate non-admin attacker token still need corresponding acceptance. A local source checkpoint is not publication approval.
