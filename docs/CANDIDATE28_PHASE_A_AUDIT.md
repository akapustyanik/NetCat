# Candidate28 frozen-artifact audit — 2026-09-27

## Verdict

**CANDIDATE28_VM_INCOMPLETE**. This is not publication approval. Candidate28 production code/artifacts were not edited or rebuilt during this audit. All subsequent production work belongs to Candidate29.

## Artifact and source provenance

Frozen EXE SHA256: `A0D0EED88D4A3373DDC52051387AF9DD064B5DF85BAA294241F54D8E8CD2F555`.
Both existing Candidate28 ZIPs: `EE7E0287A724CF135D49761B1D59A8FC263F213E237D2FF7E16C24F9E3348490`.
Guest EXE hash independently matches. Candidate25–27 match the supplied immutable hashes.

`artifacts/Candidate28-phaseA/freeze.json` records HEAD `72c5ee356983e439c9f58fab787d41a3c4b0e012`, inherited dirty worktree, per-source hashes, artifact sizes/timestamps. Private diff and code snapshot are retained separately; they are not a release ZIP.

**Current worktree is not the frozen build source.** `OpenVpnRouteJournal.cs` was modified at 19:26:21, after EXE build at 18:41:34. Its cleanup now suppresses removal errors and ignores command exit status when no capture callback exists. Extracted frozen `NetCat.Network.dll` contains the prior removal-failure diagnostic which current source lacks. Exact historical build source is not established by timestamps alone. Do not attribute current-source test results to the frozen EXE.

## Local regression

No completed Candidate28 full TRX was found. The existing `tests/NetCat.Tests/TestResults/full-suite.trx` is an older 880-case run, not the claimed 1061-case result.

Fresh current-source run: **1060 passed, 1 failed, 0 skipped, 1061 total**, 8m30s. Failure: `Candidate26EgressTests.Udp256SimultaneousDestinationsAndMoreThan300SequentialWork` (receive timeout). Immediate isolated rerun also failed, this time with Winsock buffer/resource exhaustion during UDP bind. Neither result is suppressed.

Host observation: unrelated `MSI.CentralServer` owned over 9000 UDP endpoints. No host process was stopped and no port ranges/network settings were changed. This is resource-pressure evidence, not proof that every timeout has the same cause.

Same compiled test methods, with production DLLs extracted from the immutable EXE, passed in the VM: C26 UDP 256 simultaneous/>300 sequential (4.7s), C19 >256 sequential clients (31.1s). See `frozen-udp-vm.json`. This is targeted artifact validation, not a full-suite PASS.

Actual-name comparison: Candidate27 **1020**, current Candidate28 **1061**, **41 added**, **0 removed**, **0 skipped**, no renamed mappings required. See `test-inventory-comparison.json`. Both requested owner tests existed at freeze; their sufficiency still requires opposite-direction/current-owner coverage in Candidate29.

`dotnet build NetCat.sln -c Release --no-restore -warnaserror`: 0 warnings, 0 errors. `Build-Test.ps1` was inspected but deliberately not executed with Candidate28 name: it publishes and could create a different build. Existing claimed script run has no verified final build transcript here.

## Gemini evidence reassessment

File inventory/hashes and per-file COMPLETE/INCOMPLETE/rerun assessment are in `evidence-inventory-hashes.json` and `evidence-assessment.json`.

* Startup, DAD, crash recovery, Ethernet recovery, default-route scenarios have reported observations; older JSON generally lacks explicit artifact hash/before-after identity binding.
* Tests 8/9/11 used a runner writing desired-state files. Running NetCat does not consume these as UI commands. They do not prove OFF/profile switching/repeated Apply.
* Test 10 originally reported failed repair after that ineffective trigger. **Actual UI Apply now passes** with unchanged PID, control revision and route owner. Do not label the old harness result a confirmed repair-path production defect. Automatic detection of silent route deletion remains a separate question.
* Test 15 killed Xray only; it did not test a sidecar crash.
* Security script hard-coded `CredentialsDistinct=true`; searching log text is not credential-channel proof. Non-loopback TUN datapath listeners must be distinguished from exposed application services. Reclassification alone is insufficient.

## Additional developer VM checks completed

Checkpoint `05-Candidate28-PhaseA-Frozen` created after confirming `01-NetCat-Test-Ready` exists. Guest-only changes; no host NIC changes.

1. Frozen artifact hash verified.
2. Real sidecar crash: recovered; corporate HTTP succeeds. Main sing-box, Xray, OpenVPN PIDs, TUN GUID/ifIndex, router config hash, route owner unchanged. Private full network snapshots remain **inside guest**, sanitized result in `sidecar-crash.json`.
3. Interactive UI same-generation repair: remove exact owned route, invoke actual Apply button, route restored; PID/owner/control revision preserved. Original route restored in finally if test fails.
4. Interactive UI OFF during crash recovery: no OpenVPN process and no journal; UI ON restored afterward. `ui-result.json`.
5. Frozen-assembly UDP stress as above.

Temporary interactive scheduled task removed. Exactly one guest NetCat and one OpenVPN process remained after checks.

## Not verified / remaining mandatory matrix

No complete runtime proof for TCP/UDP literal and hostname exact-/32 flows after replacement, same-IP refcount, alternate-profile switch during recovery, external long-lived TCP during no-op Apply, activation-leak flood with controlled DNS/direct/main-VPN counters, independent foreign-route preservation, or actual credential separation. Existing default-route and crash/soak evidence needs full identity-bound snapshots to meet the new matrix. No controlled corporate UDP/echo endpoint fixture was established in this pass. These gaps prevent PASS; they must not be replaced by unit results.

## Candidate27 log correction

Do not identify an unrelated `diagnostic(20260927-145657).log` as Y/W evidence. The local `Desktop/diagnostic.log` actually inspected here has SHA256 `7368216E6D0A4CE7AF21D1D8E5490EEB1F268451694E4A72793CD0010F75C6F1`, 50027 lines, 4 StartOpenVpn actions, 7 generation-ready events and 157 stale-generation errors. Another local guest-log copy has a different hash and the same event counts. These content facts are verified; **authenticated provenance linking either file to the original Y/W run is not established**. No contents/addresses/configuration are included in this report.

Monotonic revision reset is REPRODUCED BY CODE/DETERMINISTIC TEST. Assigning it to Y/W remains PLAUSIBLE ROOT CAUSE until original run provenance is authenticated. Journal ownership conflict protection is a DEFENSIVE FIX, not a raw-log-confirmed Y/W trigger. `RECONCILE gen` means coordinator pass revision, not OpenVPN control revision or RouteOwnerId.
