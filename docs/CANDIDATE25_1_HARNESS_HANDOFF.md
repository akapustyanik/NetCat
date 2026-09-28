# Candidate25.1 — verification harness handoff

This is a harness change, not a new production candidate or a publication verdict.
The existing Candidate25 release remains immutable. No Hyper-V session, reboot,
real VPN/Site-A acceptance, Internet updater, soak, full deterministic suite,
release packaging or final audit ZIP was executed during this pass.

## A–E. Scope and immutable baseline

**A. Scripts changed/added:**

- `scripts/Run-Candidate25-FullSystemAcceptance.ps1`
- `scripts/Run-Candidate25-Autostart.ps1`
- `scripts/verification/Measurements.ps1`
- `scripts/verification/Invoke-GuestStage.ps1`
- `scripts/Test-Candidate25Evidence.ps1`
- `scripts/Test-ShareablePrivacy.py`
- `scripts/Prepare-PrivacyFixture.py`
- `scripts/Pack-Candidate25-SourceSnapshot.ps1`

**B. VM acceptance:** `tests/NetCat.VmAcceptance/Program.cs`: offline evaluator/
validator modes, production autostart registration/restore, disposable geosite
transaction measurements and typed OpenVPN status checks. Existing native test
selection has not been rerun or removed.

**C. Test-only additions:** `VerificationModel.cs`, `VerificationHarnessTests.cs`,
`VerificationCollectors.Tests.ps1`, `test_verification_privacy.py` under
`tests/NetCat.Tests/`. No existing networking test assertion was weakened. No
historical address literal required replacement: the known-value scan found zero
matches in production/test/script sources.

**D. Production source files changed in this pass: NONE.** The checkout already
contained unrelated changes before this task. Comparison is against this pass's
saved file hashes, not a claim that `git status` is clean. The 119 captured
production source files are unchanged.

**E. Release SHA256, before and after:**

```text
2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3
```

Local evidence: `artifacts/Candidate25.1-harness-local/immutable-before.json` and
`immutable-after.json`. The executable in
`artifacts/NetCat-1.0.0-beta.1-Candidate25/NetCat.exe` was not rebuilt or replaced.

## F–H. Verdicts and tests

**F. Removed misleading success paths:** manual deployment no longer assigns
unconditional PASS; foreign termination is calculated from an explicit kill
ledger; crash success no longer depends on only two engines; soak no longer uses
whole-run first/last memory delta or checks only the primary process. Broad
process-name termination and certificate acceptance callbacks are removed from
the corrected orchestration. Exit has no kill fallback. Unknown reboot scenarios
fail rather than pass. Module metadata failures in any managed module affect
updater success.

`ProcessKillUsed=false` in the graceful collector documents its actual control
flow: it contains no process termination path. Likewise the autostart collector
never starts NetCat after reboot. These are not inferred from process absence.

**G. Calculated predicates:** schema 25.1 envelopes contain Candidate, RunId,
StartTime, EndTime, DurationSeconds, raw Inputs, named Assertions with Expected/
Actual/Passed, derived Metrics and computed Status. Missing fields, invalid
numbers, invalid sample times and unsupported scenarios fail evaluation. The
validator rebuilds the complete object, including metrics and assertions.
Soak, crash, network and graceful scenarios also require a healthy initial main
VPN/OpenVPN state; an app that never started cannot pass an exit test.

**H. Tests:** all 14 requested names are present. Additional tests cover latest
TUN observation, negative measurements, forged metric values, JSON round trips,
typed lifecycle counters, exact Windows process ownership, route-journal
selection, current-run byte offsets, invalid TLS, inconsistent availability,
counter arithmetic and OpenVPN replacement-process evidence.

## I. Soak algorithm

Discard the first 40% of samples; use the last at most 10 remaining samples.
Compute working-set and private-memory min/max/range and least-squares slope
using actual timestamps in minutes. Limits are test-only named constants:
50 MB range and absolute slope <=5 MB/min, handle range <=50, thread range <=5,
unchanged owned process/route counts, and >=95% TUN/OpenVPN/Site-A availability.
Handle/thread/process/route start/end/delta/max/range are retained. These are
diagnostic acceptance tolerances, not claims about production resource limits.

All six roles retain PID, creation time, active/alive state for every sample.
An identity change/disappearance records UnexpectedTermination; an appearing
replacement records Recovery. No restarts are expected in this soak scenario.
All observed unexpected fatalities must be zero. **This is sampled lifecycle
evidence, not proof that a transient child between two samples never existed.**
The observation scope is explicitly recorded in Metrics. Crash injections are
recorded separately as expected harness actions.

HTTPS probes share one implementation, use normal hostname/chain validation,
read only the HTTP status line, and retain no body, hostname or resolved IP.
TUN health requires the latest current-window `TUN_OBSERVE` to contain both
`runtimeLifecycle=Running` and `finalStatus=Healthy` on the same line.

## J–L. Ownership, restarts and network recovery

**J. Crash ownership:** exact Candidate25 application path; exact module path;
CIM PID/creation identity; known primary NetCat parent identity; exact runtime
file (`router.json`, `xray.json`, `openvpn/openvpn.conf`,
`openvpn-gateway/gateway.json`, `zapret/zapret-hosts.txt`). Ambiguous or inaccessible
ownership does not count as clean. Before killing, re-enumerate ownership, open
the process handle and compare its creation time to CIM precision. A reused PID
must not be killed. Only the selected owned handle is terminated.

All initially active engines must pass. An initially active engine disappearing
before its injection fails; it cannot become NotApplicable. Inactive engines
are NotApplicable. Foreign identities are captured before/during/after; explicit
kill-ledger intersection must be empty. Natural foreign exits are not treated
as harness terminations. **Production's foreign-termination telemetry remains
NotVerified**: the harness does not pretend its ledger proves every product-side
termination decision. After graceful exit, all recorded owned descendants must
be absent.

**K. Logical starts:** use `MAIN_ROUTER lifecycle=... -> Starting`,
`ACTION StartOpenVpn result=ok/failed` (exclude deferred),
`OPENVPN_SIDECAR state=started pid=...`, distinct Zapret started PIDs. Zapret can
emit the same PID from two production locations; duplicates are not new starts.
Xray uses observed PID/creation changes. Count only bytes appended after the
scenario's offset. Log truncation blocks evidence rather than reading old data.
OpenVPN process replacement count is separate from long-reconnect signals.
Successful OpenVPN crash recovery cannot report zero replacement processes.

Counters measure logical lifecycle attempts, not stdout lines or internal bind
retry iterations. Before/after/delta arithmetic is validated. Allowed attempts
come from the production RuntimePlanner schedule or an offline simulation of
OpenVpnRetryController. Network recovery permits the additional initial attempt
for the physical-network transition. Sidecar uses the parent component backoff,
not an arbitrary generic log-line threshold. These are total-window upper bounds;
the harness does not claim to prove exact timing of every retry.

**L. Network:** caller must provide the explicit disposable guest direct-uplink
ifIndex. No first-adapter heuristic. Capture log offset before disable; always
attempt re-enable in finally. Record physical down/up, WaitForPhysicalNetwork,
retry/reconcile/start counters, latest authoritative TUN observation, OpenVPN
ready state, certificate-validated Site-A HTTP result, stale owned-route count
and elapsed time. Final PASS requires every recovery predicate and each bound.
Owned route keys come only from schema-3 `openvpn-route.json`, using exact
interface/prefix/gateway/metric; engine `router.json` and rule-set
`owned-routes.json` are not OS journals. Keys stay guest-local; exports contain
counts. Previously recorded keys are retained to detect leftover routes after
journal deletion. No broad default-route heuristic is used.

## M–N. Updater and Windows autostart

**M. Updater:** operate in a unique disposable directory outside shareable
evidence. Copy actual geosite data and installed-version metadata, check remote
release, install only when newer, validate SHA256 and Geodata, roll back, then
compare both restored version and hash. Record all requested transaction fields.
Download success is established by completed InstallAsync; artifact verification
also independently compares installed raw geosite SHA256 to the release hash.
If installation throws, downstream phases remain false, never guessed successful.
Errors expose type only. A no-update result is explicitly NotApplicable for the
real transaction; it cannot satisfy the post-update reboot predicate.

Overall updater PASS requires every metadata check, typed OpenVPN semantics,
synthetic rollback, and the complete real transaction when applicable. OpenVPN
installed/supported 2.6.22, upstream 2.6.23, no trusted automatic artifact,
AutoUpdateUnsupported/Current remain required. **Trusted OpenVPN 2.6.23 /Qspectre
gate remains BLOCKED.** No production update policy changed.

**N. Autostart is an official product feature:** per-user scheduled task via
WindowsStartupTasks/AutostartService, interactive logon, `--autostart`, no stored
password. Separate host script prepares via production APIs, saves original
task/settings privately, records boot identity, reboots once, never launches
NetCat manually after reboot, checks exact path/hash/count/desired state/TUN/
OpenVPN, then restores the original task and setting. Restoration is attempted
even if graceful shutdown fails. No autologon credentials are configured.
No interactive logon within timeout => Blocked. VM unreachable => no verification
claim; the private backup remains available for `--autostart-restore`.

Precondition: already-imported profiles and persisted main VPN + OpenVPN ON,
RestoreConnectionsOnStartup enabled. Run the short healthy scenario first if
needed. Legacy autostart registration blocks this scenario rather than deleting
unpreserved legacy state. This scenario has **not** been run by Astra.

The old five-reboot matrix now uses common health/ownership measurements and
scenario-specific predicates. Zapret requires desired ON before reboot. Reboot
five requires an actual successful transaction proof with this run's ID and a
timestamp before the boot. It was not rerun.

## O–Q. Privacy, evidence validation and local results

**O. Privacy:** user's external fixture was normalized locally. Supplied
subscription URLs were resolved only to extract profile endpoints into that
excluded fixture; no URL/profile data was printed or packaged. `.ovpn` network
directives were parsed locally; adjacent `.key`, `.p12` and the credential XML
were not read. The original input is retained privately alongside the fixture.
The latest saved normalized fixture was used for scanning. No whole-RFC1918
replacement was performed; no known real topology matches required test edits.

Scanner requires all three categories, never prints matched values, scans UTF-8/
UTF-16 and nested ZIP entries with size/depth limits, rejects missing inputs and
incomplete fixtures, and flags sensitive filenames. Generic key/credential/
subscription/PKCS12 patterns are additional to exact known values. Eight exact
reviewed synthetic profile-literal hashes are exempt from only the generic
subscription check; known-value checks always win. `wss://` is not `ss://`.
An edited/unreviewed example is not automatically exempt.

The snapshot script traverses an explicit source allowlist before copying,
rejects reparse points, excludes every bin/obj/TestResults/artifacts/Git tree,
archives/profiles/credentials/VM fixtures, sorts entries ordinally and fixes ZIP
timestamps/attributes. It scans both selected inputs and the finished archive.
It refuses to overwrite an existing ZIP. **No snapshot was created in this pass.**

**P. Validator:** `scripts/Test-Candidate25Evidence.ps1` invokes the offline
runner validator. Validating a ConfirmedFail object successfully means the object
is internally consistent, not that its scenario passed. The CLI was checked with
an intentional bad hash: evaluator exit 1; consistent failure validator exit 0;
forged ConfirmedPass validator exit 1. Outputs are under
`artifacts/Candidate25.1-harness-local/` and are synthetic, not VM evidence.

**Q. Local verification:** 30 targeted xUnit tests passed, zero failed/skipped;
15 privacy unit tests; relevant VM runner build with zero warnings/errors;
seven changed PowerShell files parsed without errors, including the collector
fixture executed under Windows PowerShell 5.1. See `harness.trx`, `targeted.log`,
`build.log`, `privacy-tests.log`, `powershell-syntax.json`, `offline-cli-result.json`
and `privacy-source.json`. The historical 892-test suite was not rerun.

DomainAccessControl and StrictNetworkFailClosed are separate. The former can
pass only for measured OFF HTTP403 / ON HTTP200 plus observed corporate route;
the latter remains NotVerified. The existing OFF-only UX scenario never claims
that it proved the ON path. Historical confirmation does not become newly
verified evidence without a current run.

## R. Minimal Gemini rerun

Do not rebuild the production release. Do not rerun five reboots or the full suite.
Use the existing disposable VM/checkpoint/imports, not the working host network.

1. `dotnet build tests/NetCat.VmAcceptance/NetCat.VmAcceptance.csproj`
2. `dotnet test tests/NetCat.Tests/NetCat.Tests.csproj --filter FullyQualifiedName~VerificationHarnessTests --no-restore`
3. `python -m unittest discover -s tests/NetCat.Tests -p test_verification_privacy.py -v`
4. Copy the **test runner build output only** into
   `C:\NetCat-C25-acceptance\work\runner\` via PowerShell Direct. Never copy over
   `C:\NetCat-C25-acceptance\work\NetCat.exe`. Verify its immutable hash first.
5. Run corrected stages 9–14:

```powershell
# Set this to the VM's previously verified separate direct uplink; never a host NIC.
$guestDirectIfIndex = <verified-guest-ifIndex>
.\scripts\Run-Candidate25-FullSystemAcceptance.ps1 -MinStage 9 -MaxStage 14 `
    -SoakMinutes 5 -PhysicalInterfaceIndex $guestDirectIfIndex
```

This invokes crash, network recovery, updater (schema changed), graceful exit,
5-minute soak and manual-deployment verification. Helpers are copied to the VM
by the script. Existing guest `site-a.txt` is used; no secret need be passed in
command arguments. Manual deployment is verified in place at `C:\NetCat-C25-manual`;
the harness no longer deletes/recreates it or copies the runner into it. If that
directory is missing/stale, deploy the immutable clean release separately and
rerun only stage 14.

6. One autostart reboot: `.\scripts\Run-Candidate25-Autostart.ps1`.
   An interactive VM user logon is necessary. No manual NetCat launch after boot.
7. Privacy scan the exact intended shareable source/evidence and eventual archives:

```powershell
python scripts/Test-ShareablePrivacy.py `
  --fixture "$env:LOCALAPPDATA\NetCat-Test\privacy-fixture.json" `
  --output artifacts/privacy-final.json `
  src tests scripts docs artifacts/Gemini-Candidate25-full-audit/vm
.\scripts\Test-Candidate25Evidence.ps1 `
  -EvidenceDirectory artifacts/Gemini-Candidate25-full-audit/vm
```

Raw logs, private backups, subscription sources, keys and credentials are never
shareable evidence. The main orchestration exports only schema-validated 25.1
JSON. Inspect each scenario Status, not merely validator exit code. Soak/crash/
network/updater/autostart/graceful/manual acceptance remains **NOT VERIFIED by
Astra** until Gemini executes these collectors. No publication-ready claim.
