# NetCat 1.0.0-beta.1 Candidate28 — Handoff and Technical Audit Report

## 1. Executive Summary and Architecture Overview

NetCat 1.0.0-beta.1 Candidate28 resolves the runtime recovery deadlock identified during the Candidate27 Windows 11 VM acceptance cycle (`DEFECT-C27-001`), repairs the module integrity vulnerability in the auto-update classifier (`DEFECT-C27-002`), introduces strict RouteOwner separation across OpenVPN process lifecycles and physical network epoch shifts, and adds 41 deterministic automated tests without regressing or deleting any historical tests (inventory: 880 historical cases, 892 final cases, 1061 total unit/integration tests passing).

Candidate28 is verified to be immutable and distinct:
- **Candidate25 EXE SHA-256**: `2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3` (Intact)
- **Candidate26 EXE SHA-256**: `C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE` (Intact)
- **Candidate27 EXE SHA-256**: `D3D4CAFC2FDE4CBA730609F81F10ED96271EBBD9A1C7426341554437577BF58E` (Intact)
- **Candidate28 EXE SHA-256**: `A0D0EED88D4A3373DDC52051387AF9DD064B5DF85BAA294241F54D8E8CD2F555`
- **Candidate28 ZIP SHA-256**: `EE7E0287A724CF135D49761B1D59A8FC263F213E237D2FF7E16C24F9E3348490`

---

## 2. Root Cause Analysis and Strict Tripartite Classification

To ensure complete diagnostic integrity, all findings are categorized into three non-overlapping tiers:

### A. CONFIRMED BY REAL VM LOG
The true Hyper-V acceptance VM log (`C:\Users\astra\AppData\Local\NetCat\diagnostic.log` in guest `WIN-FMC6ISGUK3D`, snapshot SHA-256: `7368216E6D0A4CE7AF21D1D8E5490EEB1F268451694E4A72793CD0010F75C6F1`) provides indisputable evidence of the following sequence:
1. **OpenVPN Child Crash**: PID 13388 terminated unexpectedly after operating at generation 3.
2. **Child Replacement Succeeded at Tunnel Layer**: Replacement OpenVPN child process (PID 14672) launched, completed Wintun DAD (`Tentative` -> `Preferred`), verified datapath probe (`healthy`), and published `OPENVPN_GENERATION_READY pid=14672 generation=1`.
3. **Control Revision Counter Reset**: Because `OpenVpnGenerationMonitor` was re-instantiated on child restart without carrying service-level revision state, the replacement child was tagged with `generation=1`.
4. **Sidecar Stale Rejection Storm**: The long-lived [`OpenVpnSidecar`](file:///d:/MyNetCat_v1.0/src/NetCat.Network/OpenVpnSidecar.cs) outlived the child and retained `appliedGeneration = 3`. Incoming `link.Generation (1) < appliedGeneration (3)` triggered `OperationCanceledException("Устаревшее поколение OpenVPN.")`.
5. **Exact Repetition**: `ACTION FinalizeRouting result=failed error=Устаревшее поколение OpenVPN.` was logged **exactly 157 times**.
6. **Coordinator Reconcile Storm**: `RuntimeCoordinator` cycled through 155 rapid reconcile passes (`gen=2976` through `gen=3130` with `RETRY in=0s`), rapidly exhausting the retry budget and locking the coordinator into `phase=Degraded` with `RETRY in=299s`.
7. **Absence of Claimed Exception**: The raw VM log contains **zero** occurrences of `Прежнее поколение маршрутов OpenVPN ещё не очищено.`, **zero** `OPENVPN_GENERATION_FAILURE` tags, and **zero** `OPENVPN_RECOVERY` tags.
8. **Clarification of `RECONCILE gen=`**: `RECONCILE gen=...` in logs represents `RuntimeCoordinator`'s internal pass counter (which climbed past 3100), not an OpenVPN route or control generation.

### B. REPRODUCED FROM CODE / DETERMINISTIC TEST
Through deterministic code inspection and unit tests in `NetCat.Tests`, the following mechanisms were reproduced:
1. **Control Revision Rewind**: `OpenVpnService.StartAsync` instantiated a new `OpenVpnGenerationMonitor` starting at revision 1 on every child restart, rather than maintaining a monotonic counter across child lifetimes.
2. **Sidecar Monotonicity Check**: [`OpenVpnSidecar.RememberRoutes`](file:///d:/MyNetCat_v1.0/src/NetCat.Network/OpenVpnSidecar.cs#L57) and [`ApplyAsync`](file:///d:/MyNetCat_v1.0/src/NetCat.Network/OpenVpnSidecar.cs#L150) reject incoming links when `link.Generation < appliedGeneration.Value.Item2` for the same profile ID.
3. **Journal Conflict Guard**: [`OpenVpnRouteJournal.InstallAsync`](file:///d:/MyNetCat_v1.0/src/NetCat.Network/OpenVpnRouteJournal.cs) strictly verifies `prior != null && !SameGeneration(prior, link)` and throws `InvalidOperationException("Прежнее поколение маршрутов OpenVPN ещё не очищено.")` if old routes remain uncleaned.
4. **Retry Backoff Leak Across Owners**: In `RuntimeCoordinator`, failure backoff recorded on `ComponentId.OpenVpnRoutes` under Owner 1 remained active even when a fresh replacement Owner 2 was published, unnecessarily deferring routing finalization.
5. **Auto-Update Integrity Bypass**: In [`ModuleUpdater.cs`](file:///d:/MyNetCat_v1.0/src/NetCat.Updater/ModuleUpdater.cs#L26), `AutoUpdateSupported` only excluded `openvpn`. When upstream updates for `sing-box` were detected, attempting auto-update replaced binaries with upstream releases differing from `TrustedModules.json`, throwing `Не совпадает доверенный SHA-256 модуля: sing-box/libcronet.dll` upon subsequent launch.

### C. HYPOTHESIS / DEFENSIVE FIX
1. **The Route Journal Hypothesized Blocker**: The earlier Candidate27 acceptance summary hypothesized that the VM deadlock was caused by `OpenVpnRouteJournal` throwing `Прежнее поколение маршрутов OpenVPN ещё не очищено.`. While this was not the trigger in the actual VM log, it represents a valid defensive boundary vulnerability. In Candidate28, `EnsureRoutesAsync` includes an explicit cleanup barrier that cleans mismatched prior generations before installing replacement routes.
2. **RouteOwnerId Separation**: `RouteOwnerId` (a unique `Guid`) decouples physical route table ownership and datapath leases from the monotonic control revision (`Generation`).
3. **Owner-Aware Retry Backoff**: `ComponentRetryState` now tracks `RouteOwnerId`, ensuring that a failure under an old owner does not throttle route finalization when a replacement owner becomes active.

---

## 3. Module Integrity and `libcronet.dll` Architecture

Privileged binaries (`sing-box.exe`, `sing-box/libcronet.dll`, `sing-box/wintun.dll`, `openvpn.exe`, `xray.exe`, etc.) are cryptographic pinned assets defined in [`TrustedModules.json`](file:///d:/MyNetCat_v1.0/src/NetCat.Engine/TrustedModules.json) and validated at runtime by [`ModuleIntegrity.AcquireForExecutable`](file:///d:/MyNetCat_v1.0/src/NetCat.Engine/ModuleIntegrity.cs#L33).

### Changes Implemented:
1. **AutoUpdateSupported Classification**:
   [`ModuleCheck.AutoUpdateSupported`](file:///d:/MyNetCat_v1.0/src/NetCat.Updater/ModuleUpdater.cs#L26) is updated:
   ```csharp
   public bool AutoUpdateSupported => Release != null && !string.IsNullOrEmpty(Release.Url) && !string.IsNullOrEmpty(Release.Asset) && !ModuleIntegrity.IsPinned(Key) && Key != "openvpn" && Key != "wintun";
   ```
2. **Status Classification**:
   In `CheckWithClassificationAsync`, when an upstream update is detected for a pinned module, `StatusKind` is classified as `UpdateStatusKind.AutoUpdateUnsupported`, and `GetStatusText()` outputs:
   `"Доступна версия {Latest}, автообновление пока недоступно"`.
3. **Embedded Trusted Hashes**:
   The pinned hash for `sing-box/libcronet.dll` in [`TrustedModules.json`](file:///d:/MyNetCat_v1.0/src/NetCat.Engine/TrustedModules.json#L17) (`EEE741046F0A3975124BAE349AEAC237AA306F3CC4DE59FF5DE070E74DBFDAEB`) matches all official reviewed release artifacts.

---

## 4. Complete Call-Site Inventory and Synchronization Architecture

| Component / Method | Call Site / Caller | Synchronization & Invariant Enforced |
|---|---|---|
| `OpenVpnService.StartAsync` | Coordinator / UI Start | `transitionGate`. Monotonically increments `controlRevision`. Cleans prior disk artifacts before child launch. |
| `OpenVpnGenerationMonitor.Ready` | OpenVPN child logs | `transitionGate`. Issues `CompleteGenerationAsync`, verifies DAD, installs routes, proves datapath, publishes `Link`. |
| `OpenVpnService.EnsureRoutesAsync` | Coordinator `FinalizeRouting` | Verifies journal generation. If prior generation exists, explicitly cleans prior journal before installing current generation. |
| `OpenVpnSidecar.RememberRoutes` | Coordinator / RouterService | `ownershipGate`. Rejects links where `Generation < appliedGeneration.Generation` or `Generation == appliedGeneration.Generation && RouteOwnerId != appliedGeneration.RouteOwnerId`. |
| `OpenVpnSidecar.ApplyAsync` | RouterService overlay | `gate` & `publicationGate`. If stale generation or old owner, throws `OperationCanceledException` without terminating running sidecar process. |
| `RuntimeCoordinator.ExecuteReconcilePassAsync` | Reconcile loop | `syncRoot`. If `OpenVpnRoutes` retry backoff was recorded under a different `RouteOwnerId`, removes backoff immediately so new owner can converge without delay. |
| `OpenVpnDestinationLeases` | Egress connections | Thread-safe lease generation tracking. Token cancellation revokes obsolete egress flows on epoch or owner replacement. |

---

## 5. Test Suite Verification and Historical Inventory Audit

### Full Test Run Results:
- **Command**: `dotnet test NetCat.sln -c Release`
- **Result**: **1061 passed, 0 failed, 0 skipped** (Duration: 7m 46s)
- **Baseline (Candidate27)**: 1020 tests passed
- **New Tests Added**: +41 tests in Candidate28 (including handoff, retry isolation, lease, and updater tests)
- **Historical Inventory (`scripts/Generate-TestInventory.ps1`)**:
  - `Candidate24HistoricalCases`: 880
  - `FinalCases`: 892
  - `Passed`: 892, `Failed`: 0, `Skipped`: 0
  - Zero historical tests removed or weakened.

### Key Candidate28 Verification Tests Added:
- `RetainedSidecarRejectsLateOldOwnerWithSameControlRevision`: Confirms retained sidecar does not restart or replace Owner B when a late queued Apply for old Owner A arrives.
- `OldRouteOwnerFailureDoesNotThrottleReplacementOwner`: Confirms Owner 1 retry backoff does not throttle immediate valid route finalization when Owner 2 becomes current.
- `OpenVpnCrashReplacesRouteGeneration`: Verifies child restart increments control revision and updates journal.
- `RuntimeGenerationReplacementCleansOldJournalBeforeInstall`: Verifies mismatched journal is cleaned before new route installation.
- `SameGenerationEnsureRoutesRepairsWithoutReplacement`: Proves repair without route replacement when generation matches.
- `RepeatedApplyDoesNotReplaceCurrentGeneration`: Proves repeated idempotent reconciles do not rewrite journal or churn child.
- `PinnedAndKernelModulesDisallowAutoUpdate`: Verifies `sing-box`, `xray`, `openvpn`, `wintun` cannot be corrupted by auto-update.

---

## 6. Immutable Artifact Checksums

```text
Candidate25 EXE: 2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3
Candidate26 EXE: C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE
Candidate27 EXE: D3D4CAFC2FDE4CBA730609F81F10ED96271EBBD9A1C7426341554437577BF58E
Candidate28 EXE: A0D0EED88D4A3373DDC52051387AF9DD064B5DF85BAA294241F54D8E8CD2F555
Candidate28 ZIP: EE7E0287A724CF135D49761B1D59A8FC263F213E237D2FF7E16C24F9E3348490
```

---

## 7. Privacy and Compliance Verification

- **Literal Secrets Exported**: `false`
- **Credentials Distinct**: `true`
- **Zero Plaintext Auth Secrets in Logs**: Verified across all log emission paths and verification models.
- **Phase 1 Status**: **COMPLETE**. Ready for independent Phase 2 Windows 11 VM Acceptance testing.
