# Candidate29 developer handoff

Date: 2026-09-28. Branch: `codex/candidate29`. Base HEAD: `72c5ee356983e439c9f58fab787d41a3c4b0e012`, with inherited uncommitted Candidate21–28 work. This is a local review candidate, not publication approval. No release was published. No host VPN, NIC, DNS or routes were stopped or modified.

## A–I: frozen Candidate28 and provenance

**A. Frozen EXE:** `A0D0EED88D4A3373DDC52051387AF9DD064B5DF85BAA294241F54D8E8CD2F555`. Existing Candidate28 ZIP/review ZIP: `EE7E0287A724CF135D49761B1D59A8FC263F213E237D2FF7E16C24F9E3348490`.

**B. Source consistency:** not established. The freeze found a route-journal source change after the EXE timestamp, corroborated by inspecting the frozen bundled DLL. Current-source tests are not evidence of the exact frozen build source. Candidate28 was not rebuilt.

**C. Gemini inventory:** `artifacts/Candidate28-phaseA/evidence-inventory-hashes.json` and `evidence-assessment.json` list files, hashes, completeness and rerun needs. See `docs/CANDIDATE28_PHASE_A_AUDIT.md` for the full assessment.

**D. Prior complete evidence:** startup, DAD, process/network recovery and default-route scenarios have existing observations. Most do not bind before/after state to the artifact identity strongly enough for the entire new mandatory matrix. Tests 8/9/11 used desired-state file edits rather than live application commands. CredentialsDistinct was hard-coded in an old collector; this does not prove channel separation.

**E. Completed here:** frozen EXE identity, actual interactive UI Apply repairing an owned route without changing owner/PID, actual UI OFF during OpenVPN crash recovery and subsequent ON, real sidecar crash with recovery and stable main/Xray/OpenVPN/TUN identity, frozen-assembly native UDP stress. Private full snapshots remain in the guest. Shareable summaries are in `Candidate28-phaseA`.

**F. Local baseline:** 1060 passed, 1 failed, 0 skipped, total 1061; native UDP receive timeout. Isolated repeat failed with Winsock resource exhaustion. Host observation found over 9000 unrelated UDP sockets; these were not terminated. Both frozen-assembly UDP tests passed in the VM. Neither first failure is erased. Candidate27 inventory 1020; Candidate28 1061; 41 additions, zero removals. Build: zero warnings/errors.

**G. Verdict: CANDIDATE28_VM_INCOMPLETE.** Missing controlled literal/hostname TCP+UDP, replacement/refcount/long-lived/leak-detector and other identity-bound matrix evidence prevents PASS.

**H. Defects found:** current post-build WIP journal cleanup ignored command failure without a capture callback; Candidate29 restores fail-closed retention. Candidate28's retained-sidecar guard also cannot authorize a legitimate replacement RouteOwnerId at the same control revision. That defect is reproduced by deterministic/native tests, not attributed to an unauthenticated Y/W log.

**I. Evidence classification:** the unrelated Candidate27 desktop log is not authenticated Y/W evidence. The exact inspected copies and safe counters are recorded in the Phase A audit. Control revision reset: REPRODUCED BY CODE. Its role in original Y/W: PLAUSIBLE. Ownership conflict hardening: DEFENSIVE FIX. Do not turn those into CONFIRMED BY RAW VM EVIDENCE.

## J–O: updater

**J. Early reference:** earliest local public tag `v0.1.0`, especially `my-vpn-zapret-wpf/ServiceLib/Handler/ZapretHandler.cs`. Local history was used rather than assuming current upstream behavior.

**K. Early/current difference:** early flows downloaded/replaced component files and restarted processes directly. The modern trust boundary pins privileged executable/DLL sets to the reviewed NetCat image. Reintroducing arbitrary adjacent hash manifests would remove that boundary, so the new component publisher manifest is cryptographically authenticated.

**L. Why sing-box was visible but not queued:** upstream availability and support for a trusted install were separate decisions. Candidate28 explicitly classified pinned modules as unsupported; the old selectable row still suggested an actionable update. Candidate29 requires valid component authorization for selection and explains the missing signed compatible package in the status.

**M. libcronet mismatch:** runtime compares the complete privileged set to embedded hashes. Replacing some files or an entire different upstream version cannot match the older image's hashes. This architectural incompatibility is confirmed. Which previous user operation changed that particular DLL is NOT established from the provided log alone.

**N. One trust/version record:** `netcat-component.json` plus detached Ed25519 `netcat-component.sig` bind key, version, provider, exact asset/archive SHA256, complete files/hashes, schema/runtime API and architecture. Runtime and updater consume the same installed signed manifest; bundled embedded pins remain the fallback. Case aliases, device names, traversal, unexpected files and reparse paths are rejected. An unsigned nearby JSON cannot authorize code. `netcat-source.json` is an install-source receipt, never a trust root.

Publisher workflow, local only:

```powershell
dotnet run --project src/NetCat.ReleaseTool -c Release -- component sing-box vX.Y.Z <reviewed-complete-folder> <new-output-directory>
```

The existing release key remains outside the repository; no key is printed, copied or packaged. The command creates an archive and detached metadata; it does not publish. After compatibility and independent acceptance, the publisher may provide those three assets under the `modules-sing-box-vX.Y.Z` release. The downloader pins the exact NetCat release URL and checks the signature. Until such a reviewed release exists, upstream newer builds remain explicitly blocked. The local current-version signing fixture is not a newly released upgrade.

**O. Transaction:** download → archive verification → exact staging inventory → signed manifest/runtime verification → version/schema check → dependency gate → stop affected processes → durable hash journal → directory backup/swap → post-verification → restart desired state and health → commit. Failed startup stops new processes before restoring the entire old directory. Crash recovery validates both directory identities and refreshes ownership receipts before deleting its journal. Unexpected edits retain the journal and fail closed. A pending transaction cannot have its backup deleted by another install.

Zapret updates stop only Zapret. sing-box also suspends its OpenVPN sidecar; OpenVPN transport is not stopped. Main-router dependent updates restart the affected router. Latest desired state is reread: an intervening user OFF is not replaced by a stale saved ON. Whole-application self-update still has its separate existing stopped-state requirement. Automatic rollback is supported; the separate manual privileged-module rollback UI still requires a reviewed package.

## P–S: Zapret

**P. Earlier tester:** two HTTPS checks (`generate_204` and Discord experiments), 15-second timeout, Mozilla user agent, six-second startup wait, no explicit physical-interface proof. Candidate28 uses four HTTPS endpoints plus Discord Gateway Hello, verified TLS and a physical-bound SOCKS test router, but required all outcomes and had no disabled baseline.

**Q. Why strategies could all fail:** process readiness is not service reachability. Requiring every auxiliary endpoint and WebSocket to pass lets an unrelated endpoint failure veto usable HTTPS. This policy difference is confirmed in code and regression tests. It is not proof of the precise network failure behind every earlier user's timeout. Candidate29 records each probe with safe target alias, phase, interface, elapsed time, HTTP status and failure class. Separate DNS/TCP/TLS failure stages remain `unknown` when the HTTP/SOCKS API cannot distinguish them; they are not invented.

**R. Native parity:** `tests/NetCat.ZapretParity` runs only in a disposable Hyper-V guest. It compares the same reviewed upstream BAT, same physical-bound probe proxy/targets/DNS, working-directory and command fingerprints, hostlist hashes, adapter scoping and process cleanup. VM `general (ALT).bat`: baseline 0/4, manual 4 HTTPS + WebSocket successful, managed 4 HTTPS + WebSocket successful; zero remaining winws. Main VPN/OpenVPN stayed running. See `zapret-parity-fixed-vm.json` and `zapret-parity-fixed-probes.log`.

The first parity run was invalid: its default Discord route was VPN while the harness required Discord through Zapret. It showed manual success/managed Discord failure. That evidence is retained as `zapret-parity-vm.json`, classified HARNESS CONFIGURATION ERROR, and is not a confirmed production defect. The corrected harness explicitly sets and records both services to Zapret. No production routing relaxation was used to obtain the corrected PASS.

**S. New policy:** each selected service needs at least one usable HTTPS endpoint; optional WebSocket/API observations do not veto the group. A healthy baseline only proves availability, not DPI bypass. Baseline-to-enabled improvement is reported separately. No targets and WebSocket-only evidence cannot pass. Physical path changes invalidate the comparison. Manual startup shows “обход не подтверждён”; successful tests explicitly state that video playback and voice are untested. Existing per-probe deadlines remain bounded, and user cancellation remains immediate; no unbounded retries were introduced.

## T–V: ownership and production changes

**T. Retry:** existing Candidate28 owner-bound backoff tests are retained, including `OldRouteOwnerFailureDoesNotThrottleReplacementOwner`. Route failures bind to RouteOwnerId, not just profile/config. Replacement owners are not delayed by a predecessor's budget.

**U. Sidecar:** production consults the current destination-lease authority, comparing profile, control revision and RouteOwnerId. A legitimate same-revision replacement is accepted; late old owner and unscoped replacement cannot stop or overwrite it. Legacy unscoped configuration with no published owner can be prepared but remains egress-inactive. Actual destination connections still require a live acknowledged lease. Journal failure keeps ownership evidence; same-generation repair does not tear down reference counts. Native full-suite execution exposed an additional shutdown race: gateway Dispose returned while request-finally blocks were still releasing route leases. Candidate29 now stops acceptance, cancels requests and drains their lease cleanup before returning (15-second bound); sidecar process disposal remains in finally. A deterministic RED test held the route-removal callback and proved the premature return, then passed after the fix.

`RECONCILE gen` remains for collector compatibility and now also states `reconcileRevision`. It is NOT OpenVPN control revision. OpenVPN diagnostics separately include control revision, hashed owner/profile aliases, physical datapath epoch, journal owner, retry owner and sidecar applied owner. No raw credential or private endpoint is added by these diagnostics.

**V. Exact Candidate29 files:** generated `source-change-inventory.json` compares hashes against the Phase A frozen-source inventory, rather than attributing all inherited dirty files to this pass. Principal production changes: ComponentManifest/ModuleIntegrity; SignedComponentUpdates/ModuleUpdater/ComponentInstallJournal; coordinator/router maintenance; OpenVpnSidecar/DestinationGateway/RouteJournal and safe identity diagnostics; ZapretProbes/Validation/Service; UI module lifecycle and selection; startup recovery; release tool component signing; CandidateName metadata.

## W–Z: tests and artifacts

**W. Added:** Candidate29OwnershipTests, Candidate29UpdateTests, Candidate29TransactionTests, Candidate29MaintenanceTests, Candidate29ZapretTests, Candidate29ShutdownTests. They cover current/late ownership, failed cleanup, signature and companion mismatch, unsafe paths, every swap crash boundary, foreign file preservation, receipt failure, pending backup protection, rollback with a real held Windows file, isolated dependency stops, user OFF, physical path identity, grouped probe policy and safe diagnostics. No baseline test was removed or skipped. Two baseline fixtures were corrected: RoutingTests.TestArtifacts now creates the requested parent directory, so clean machines do not depend on stale validation folders; OpenVpnLegacyCryptoTests now separately verifies the inline PKCS12 block byte-for-byte, then excludes that opaque binary payload from the unchanged cipher-option assertions. Random Base64 could previously contain the letters RC2 without any RC2 option. No assertion was removed or relaxed.

Native developer runner `NetCat.ComponentAcceptance` in an isolated VM directory: signed current package fresh install/runtime launch, controlled failed health/whole-package rollback, and modified DLL rejection all pass. The previous-version receipt is synthetic; this does not claim actual old/new upstream binary compatibility. `NetCat.ZapretParity` provides the manual comparison workflow. Neither runner is shipped with the application.

**X. Full regression:** first run 1089 passed / 2 failed / 0 skipped, total 1091. Failures were unscoped sidecar configuration rejection and cancellation losing precedence to signature validation. Both were fixed in production with unchanged assertions; targeted rerun passed. Subsequent full-run failures are retained: host second run 1094/1095 (native UDP InvalidArgument); host Build-Test 1093/1095 (changed status text plus UDP timeout); VM compiled suite 1091/1095 (two asynchronous shutdown/journal races, status text, random PKCS12 Base64 RC2 false match); first VM Build-Test 1093/1095 (shutdown/journal race and missing clean validation directory). The status compatibility regression was fixed in production by keeping the model status and presenting the blocked reason in the UI. The shutdown race and two fixture defects were fixed as described above. Native host failures occurred with thousands of unrelated sockets and the user's VPN active; that correlation does not establish one root cause for every UDP failure. Host networking was not reset to obtain a pass. Final exact counts/TRX and actual-name preservation inventory are recorded in `validation-summary.json` and `baseline-preservation-final.json`. Python privacy collector tests: 17 passed. PowerShell collectors: ConfirmedPass.

**Y. Preservation:** `immutable-preservation.json` contains actual before/after Candidate25–28 hashes. The existing EXEs and ZIPs are not overwritten.

**Z. Candidate29:** only `NetCat-1.0.0-beta.1-Candidate29` may be built. EXE, portable review ZIP, file manifest and their SHA256 values are recorded in `artifact-hashes.json`. No automatic publication.

Privacy: changed-source/hand-off scan has zero known-value or generic matches. The complete public-module scan has zero known private values and two retained generic findings. Exact-match review identifies a compiled public OAuth endpoint adjacent to a Go string-table name, and the public cryptography parser's OPENSSH key delimiter without a key payload. `privacy-public-marker-review.json` binds these classifications to file and match hashes; raw scanner findings remain visible. This is not a blanket filename exclusion. The ZIP scan result is recorded separately.

## AA. Limits and status

CONFIRMED: code-policy/trust conflict, frozen source mismatch, first-run regressions and their results. FIXED: owner authorization, journal error retention, package trust/transactions/lifecycle, grouped Zapret validation and blocked-update UX. TESTED: automated suites and developer native runners as reported. MANUAL VM VERIFIED: frozen Candidate28 interactive checks and Candidate29 developer component/parity checks, within their stated scope.

NOT VERIFIED: independent final Candidate29 acceptance; real-PC active-component update smoke; video playback/Discord voice; all network component combinations; actual future upstream release compatibility; full corporate activation/leak matrix. BLOCKED: public sing-box/Xray component updates require publisher-reviewed signed component assets; they have not been published here. Host active VPN was deliberately left intact. Candidate28 remains VM_INCOMPLETE. Candidate29 must not be called publication-ready based on these tests.

## AB. Exact independent acceptance handoff

Use a disposable Windows 11 VM with a dedicated direct uplink, checkpoint and PowerShell Direct. Keep credentials/configs/private full snapshots local. Record candidate hashes and before/after PIDs/StartTimes, TUN GUID/index, physical interface, router hash, owner/control/physical revisions, routes, DNS/NRPT and journals. Keep an external long-lived TCP connection across operations expected not to restart main routing.

1. Repeat all 29 frozen-candidate mandatory scenarios against the new Candidate29 artifact: clean startup, DAD/real DNS readiness, no helper default, OpenVPN/sidecar/Xray crashes, Ethernet down/up/no storm, restored PUSH, literal+hostname TCP/UDP exact /32 after recovery, same destination/new owner, same-owner repair, same-IP refcounts, OFF/profile switch during recovery, physical metric/default changes, hard crash/journal cleanup, foreign routes, repeated Apply/long-lived flow, activation flood, listener security, credential separation and soak.
2. Corporate hostname activation flood: ordinary resolver, physical direct and main VPN/Xray receive zero corporate targets before commit; after commit only the corporate path. Include real reachable controlled endpoints, Rules and Global modes, TCP half-close, >300 sequential and 256 simultaneous UDP sessions.
3. Actual new signed sing-box package with EXE+DLL: check/prepare while VPN is on, compatible schema, dependency stop/restore, real main data path, current version after restart; corrupted signature/archive/DLL, interrupted download, crashes at each swap boundary and failed health rollback. Ensure no half-package and no untrusted newly installed executable. Repeat supported Zapret/geodata/Telegram updates and pinned/unsupported statuses.
4. Zapret baseline/manual/managed parity with the exact same BAT/settings and packet path: Zapret only, main only, combined, OpenVPN only and supported combined case. Count DNS/TCP/TLS/HTTP outcomes; then real YouTube playback and Discord voice. Manual works/managed fails is a release blocker. Collect arguments/working directory/environment/lists privately; export only scrubbed comparisons.
5. Verify stale DNS/route/DAD/release/retry work cannot mutate the current owner, failed cleanup retains the journal, same-generation repair preserves the main PIDs/TUN and corporate long-lived connection, and all owned processes/routes disappear on OFF/crash cleanup while foreign state remains untouched.

Any missing case stays NOT VERIFIED. Independent reviewer must not reuse developer smoke as independent final acceptance.
