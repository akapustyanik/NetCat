# Candidate27 — Windows OpenVPN address readiness

Version: 1.0.0-beta.1. Local review candidate; no release publication.
VM status: **NOT VERIFIED**. Candidate26's independent result remains **CANDIDATE26_VM_FAIL**.

## A. Root cause

DEFECT-C26-001 is a startup ordering bug. OpenVPN's control-plane initialization can finish while Windows still reports the assigned Wintun IPv4 as Tentative. A source-bound socket is not yet usable. Gemini measured the transition to Preferred approximately 2.8 seconds after assignment and observed WSAEADDRNOTAVAIL (10049) before that transition. Those measurements are supplied independent VM evidence, not an experiment rerun by Astra.

Source inspection confirms that Candidate26 could enter its TCP DNS probe immediately after control readiness. Bind throws synchronously; three consecutive attempts could fail before DAD completed. This is separate from the earlier TCP/UDP listener allocation issue. No claim is made that Windows shares TCP and UDP excluded-port ranges.

## B. Previous failure path

Control initialization completed → capture OpenVPN link → install routes → bind the still-Tentative source address → immediate socket failure → repeat three times → full-restart recovery → retry budget exhausted. Increasing the deadline for an individual attempt could not delay a synchronous Bind failure.

## C. Final design

`OpenVpnAddressReadiness` reads managed `NetworkInterface` / `UnicastIPAddressInformation.DuplicateAddressDetectionState`. It matches BOTH the IPv4 interface index and the exact IPv4 captured in `OpenVpnLink`. A Preferred address on another interface, or another address on the same interface, is insufficient. There is no production PowerShell polling, localized-text parsing, unconditional startup sleep, or routing redesign.

## D. Separate readiness and datapath deadlines

The address-readiness deadline covers Windows making the local source usable. The existing per-attempt datapath deadline covers a bound TCP DNS exchange. Neither substitutes for the other. A longer datapath deadline alone would leave the synchronous Bind failure unchanged.

## E. Address states

| State | Result |
| --- | --- |
| Preferred | Continue immediately after checking cancellation/current generation again. |
| Tentative | Await the next bounded poll. |
| Missing interface or exact address during polling | Treat as a bounded startup race. |
| Duplicate | Fail closed immediately. |
| Invalid / unknown state | Fail closed immediately. |
| Deprecated | Fail closed; not accepted for a fresh OpenVPN source. |

## F. Budgets

Address readiness: 10 seconds, monotonic elapsed time, 250 ms async polling, last wait clamped to remaining time. Preferred never waits out the entire budget. The actual TCP DNS probe retains three attempts of up to 2 seconds each, with 250 ms cancellable delays between failed attempts (at most two delays). The separate route-command bounds and existing outer connection deadline are unchanged. State-transition diagnostics contain state names, not addresses or credentials.

## G. Cancellation

Each completion operation has a linked cancellation lifetime. OFF, pending-connect cancellation, monitor invalidation, physical-network change and Dispose cancel the active operation. Both readiness delays and datapath work use its token. Even a non-cooperating injected delay is awaited with `WaitAsync(token)`. Cancellation is checked around state capture and before each datapath attempt. Production cancellation interrupts a scheduled poll without waiting for the 250 ms interval.

## H. Generation safety

Currentness requires the same monitor, current OpenVPN revision, unchanged physical/datapath epoch, and a live operation token. A stale state capture returning Preferred is rejected. Currentness is checked again before installing routes and before publishing under the existing generation guard. Old operations finish cleanup under the existing transition gate before a replacement generation can install its state. Their catch path returns without assigning `DataPathRecoveryRequired` to the new generation. An invalidation callback from an obsolete monitor is ignored before it can cancel current readiness.

## I. Route ordering

Existing-generation cleanup → capture link and validate LAN/transport/default-route policy → wait for exact local IPv4 Preferred → `OpenVpnRouteJournal.InstallAsync` → real datapath proof → publish Link/Ready and activate destination leases.

No new journal/static routes are installed while Tentative. Cleanup of a previous generation can still remove its own routes before the wait. Failure/cancellation uses the existing journal cleanup. No permanent, temporary, metric-9999, or other OpenVPN default route is introduced.

## J. Datapath proof remains mandatory

Preferred only establishes local-address usability. The retained probe binds the exact OpenVPN source, selects its interface, connects to the corporate DNS endpoint over TCP, sends a DNS protocol request and validates the response. Routes and Preferred without that exchange cannot publish Ready. The DNS request contains no customer hostname. Failure after Preferred still enters the existing bounded recovery policy.

## K. Changed files for this fix

Production/build identity:

- `src/NetCat.Network/OpenVpnAddressReadiness.cs` — new managed observation/wait.
- `src/NetCat.Network/OpenVpnService.cs` — readiness lifetime, cancellation and ordering.
- `src/NetCat.Network/OpenVpnDataPathProbe.cs` — bounded inter-attempt async delay.
- `Directory.Build.props` — Candidate27 identity; version unchanged.

Tests/harness:

- `tests/NetCat.Tests/Candidate27AddressTests.cs` — address and service lifecycle tests.
- `tests/NetCat.Tests/Candidate27EvidenceTests.cs` — synthetic-secret safe-export regression.
- `tests/NetCat.Tests/Candidate18ReconnectTests.cs`, `Candidate19StateTests.cs`, `Candidate20LifecycleTests.cs` — synthetic adapter readiness injection; existing assertions retained.
- `scripts/verification/Export-RuntimeStructure.ps1` — optional acceptance-only allowlist exporter. No production credential/export changes.
- `tests/NetCat.LifetimeProbe/Program.cs`, `tests/NetCat.Tests/LifetimeTests.cs` — atomic PID/control-file publication in the test harness, plus a deterministic held-writer regression; no process-lifetime production changes.

The working tree contains extensive inherited Candidate21–26 work. This file list describes the Candidate27 change, not the entire Git diff. The previously tested Candidate26 EXE is preserved; the dirty source tree is not asserted to be byte-identical to its original build inputs.

## L. New tests

The generated `artifacts/Candidate27-targeted/test-inventory.json` lists exact executed names and outcomes. Candidate27 coverage includes all requested DAD scenarios: Tentative→Preferred, no early probe/routes/journal, immediate Preferred, invalid states, timeout, prompt cancellation, OFF, profile switch, reconnect, physical epoch change, obsolete Preferred completion, adapter disappearance, exact interface/address matching, actual datapath still required, recovery after failed datapath, and no default route. A read-only Windows loopback test exercises the real managed state reader; it is not Wintun DAD acceptance.

Synthetic lifecycle fixtures retain a real owned stdout process and replace only external adapter/route/datapath boundaries. Native destination fixtures exercise local sockets and native sing-box. They do not manipulate host routes or create a host TUN.

## M. Regression evidence

Final complete .NET suite: **1020 passed, 0 failed, 0 skipped**. Targeted routing/recovery/DAD suite: **318 passed, 0 failed, 0 skipped**, including 25 Candidate27 cases. Lifetime harness suite: **14 passed**. Privacy-scanner unit suite: **15 passed**; collector fixture: **ConfirmedPass**. All 290 original Candidate26 routing cases and the later 292-case set are present and Passed in the final full run; no cases are missing.

See `artifacts/Candidate27-targeted/results-summary.json`, TRX files and `baseline-preservation.json`. The Candidate26 routing set is rerun with new tests, including native UDP, process/path/GeoIP dispatch, half-close, route/lease ownership, Xray recovery, OpenVPN recovery, retry budgets and soak predicates. Historical failed exploratory runs are retained; final outcomes are identified explicitly in the summary. No baseline assertion is removed or weakened.

## N. Release build

The first complete application run (`candidate27-full.trx`) produced 1018 passed, 1 failed, 0 skipped. `ChildrenAndGrandchildrenCannotOutliveOwner(kill, owner)` read its PID JSON while the child still held the writer open. `File.Exists` was being used as a readiness signal for a file created before its contents were complete. The harness now writes privately, closes the writer, then atomically renames to publish. Control commands use the same close-before-publication ordering. `ReadinessFileIsInvisibleUntilWriterCloses` deliberately holds the writer open to test this contract; the original child/grandchild termination assertions and deadlines remain intact. The final full run is recorded separately as `candidate27-full-final.trx`.

See `artifacts/Candidate27-targeted/build.log` and `publish.log` for actual results. The local artifact is `artifacts/NetCat-1.0.0-beta.1-Candidate27/NetCat.exe`; its bundled official modules and manifest are separate from all acceptance input/evidence. Do not run the new EXE over the live host session for acceptance.

Clean Release build succeeded with **0 warnings, 0 errors** (`-warnaserror`); self-contained win-x64 single-file publish succeeded. The packaging wrapper initially stopped after publish/module copy because an optional root `licenses` directory is absent. Its optional-directory handling was corrected; packaging resumed with the already-built EXE unchanged. README, third-party notices, existing bundled module files, component manifest and full-file SHA256 inventory are present. No old candidate was overwritten.

## O–Q. Immutable binaries and Candidate27 hash

`artifacts/Candidate27-targeted/artifact-hashes.json` records final hashes and verification against the starting baseline.

- Candidate25 expected: `2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3`.
- Candidate26 expected: `C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE`.
- Candidate27 SHA256: `D3D4CAFC2FDE4CBA730609F81F10ED96271EBBD9A1C7426341554437577BF58E`.

Candidate25 and Candidate26 matched these expected hashes both before work and after Candidate27 packaging.

## R. Evidence-secret investigation

The original private `Candidate26-acceptance-evidence/guest-router.json` contains literal runtime credentials; literal credential material also occurs in the Markdown acceptance report. An in-memory comparison found no matches for those extracted credential values in that evidence directory's diagnostic log. This is a scoped check, not a proof that every possible secret is absent. Only counts/booleans were emitted, in `evidence-secret-audit.json`. Original private artifacts were not altered, copied into the candidate, or printed.

The product UI/source audit did not identify a shareable raw-runtime-config exporter. The controlled `Run-Candidate25-FullSystemAcceptance.ps1` export path accepts validated typed `*-25.1.json` evidence rather than router/gateway/auth files. VM acceptance helpers that read raw configuration are separate manual diagnostic scripts. The raw configuration plus PSKs copied into narrative evidence is consistent with manual Gemini collection (A); no product collector exposure (B) was found. The exact historical copy command was not preserved, so its provenance cannot be independently proven from the current tree.

Do not share the existing raw C26 evidence directory. Before the next shareable bundle, use an explicit allowlist: validated state summaries, counts and boolean separation proof. Exclude raw router/gateway configurations, auth files, management password, OpenVPN/profile inputs, credential XML, privacy fixture, raw command lines and unreviewed logs. Never paste credentials into Markdown. This restriction also applies to ephemeral SOCKS/relay credentials.

The optional `Export-RuntimeStructure.ps1` reads a private JSON in place and emits only counts plus `ExplicitCredentialPresent`, `OwnedCredentialPresent`, `CredentialsDistinct`, and `LiteralSecretsExported=false`. Run it inside the disposable guest, and copy only its output. Its synthetic-secret test checks no literal values or endpoint are exported and the input is unchanged. It is not a general-purpose redactor for arbitrary logs, auth files or Markdown; those remain excluded unless separately sanitized and reviewed.

## S. Remaining limits

- Astra has not run Hyper-V or VM acceptance in this pass. No host NIC/route/DNS or active NetCat/VPN changes were made.
- Real Wintun DAD timing, media-loss recovery and corporate data flows remain independent VM work. A clean loopback/native fixture is not proof of those Windows scenarios.
- Missing address/interface after the exact link has been captured is polled. The pre-existing initial link-capture policy (named, up OpenVPN adapter with an IPv4) is unchanged.
- The retained corporate DNS TCP probe still requires a responding DNS protocol endpoint; Preferred cannot override an unavailable resolver.
- Candidate26's default-route/takeover and PUSH DNS VM successes do not prove its previously blocked dynamic /32 runtime paths. Source-audit PASS labels are not runtime acceptance.
- No release publication or `publication ready` conclusion is authorized by automated green tests alone.

## T. Gemini Windows VM retest

Use the disposable Windows 11 VM and a test-ready checkpoint. Verify the Candidate27 EXE hash first. Keep all credentials/configurations private inside the guest. Use PowerShell Direct so guest networking failures cannot prevent restoration; never change the host NIC.

First prove clean startup: control ready → observed Tentative → NetCat waits → Preferred → routes → bound TCP DNS proof → generation Ready. Capture timestamps/state names and a safe state snapshot. Verify no OpenVPN 0/0 appears anywhere in this window. Also inject OFF, profile switch, reconnect and physical-generation change during DAD; late old Preferred must not publish or resurrect routes.

Then execute the ORIGINAL COMPLETE Candidate26 matrix, including every previously blocked or merely code-audited scenario:

1. TCP literal IPv4 and hostname outside PUSH; UDP literal IPv4 and hostname outside PUSH. Observe exact /32 installation BEFORE external TCP dial/UDP send, and corporate-only traffic.
2. CNAME/multiple-A targets, multiple concurrent destinations, same-IP reference counting, process/path rules, GeoIP rules, repeated Apply and corporate long-lived TCP preservation.
3. TCP half-close, more than 300 sequential UDP sessions, 256 simultaneous UDP sessions, idle lease expiry, last-reference cleanup, explicit/owned channel separation.
4. Live route-install failure fails closed; foreign routes survive; OFF/crash removes all owned static and dynamic routes; old-generation DNS/route completion cannot restore removed routes.
5. Main VPN + OpenVPN active: record metrics/routes and corporate/ordinary paths; raise ONLY guest physical metric, then separately remove ONLY guest physical default. Verify no NetCat-created OpenVPN route becomes general default. Restore in `finally`, prove both paths recover, and verify zero stale helper/destination routes.
6. Same-PID OpenVPN reconnect and generation switch with active leases; OFF during reconnect; Ethernet down/up; Xray crash recovery; OpenVPN crash recovery; sidecar crash; journal recovery after hard app crash; short soak using the existing thread/memory/handle/route predicates.
7. Retain the earlier full-matrix requirements: fragmented PUSH, host /32 and gateway/metric semantics, modern DNS-only PUSH, Windows DNS/NRPT preservation, corporate IP/domain activation floods with zero pre-activation direct/DNS/main-VPN leakage, Rules/Global modes, A→B isolation, LAN overlap policy, owned-route repair and foreign-route preservation.

Before/after each scenario save safe machine-readable PID+StartTime, TUN GUID/ifIndex, selected physical index, session/generation/journal state, config SHA256 and sanitized route/DNS/NRPT snapshots. Keep an external long-lived TCP connection across actions that must not restart main sing-box/Xray/TUN. Prove no unexpected restart with identity evidence, not only UI status.

Do not issue “DAD fixed → PASS.” Only Gemini may issue **CANDIDATE27_VM_PASS**, after the full live matrix succeeds. Any omitted/infeasible case remains explicitly NOT VERIFIED or BLOCKED.
