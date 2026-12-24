# Phase 3 Review — port-bindability fix (Tasks 0–5)

Reviewer: task-review gate (spec compliance + code quality). Read-only; no git commands, no suite re-runs.
Evidence base: plan, design.md (§5/§7/§9/§10), 6 task reports, phase3-review-package.md (read once), plus five focused checks, each tied to a named risk (listed inline).

### Spec Compliance

✅ **Global Constraints**
- SingBoxConfig.cs / discord rule (:223) / zapret args / deny-list / service rules — НОЛЬ правок: none of these files appear in the package (A) diff set (package :8–1141 covers exactly the 8 tracked-modified files; SingBoxConfig absent).
- No netsh/службы/elevation в production: PortAllocator.cs (package :1142–1294) contains zero netsh/Process.Start; netsh exists only as hint text in the terminal message (PortAllocator.cs:115) and in vm-smoke.ps1 (test-only, cleanup in finally blocks, package :2094–2100/:2131–2138/:2164–2170).
- Tier-переходы только по PortCollisionException; SRE немедленно: PortAllocator.cs:103–111 (catch blocks name PortCollisionException exclusively); pinned per-tier by PortAllocatorTests.cs:190–210 (SRE InlineData ×3, asserts later-tier candidate sources never invoked).
- Probe fail-open (C9): PortAllocator.cs:39–44 (bare catch → true with comment); tested PortAllocatorTests.cs:46–53 (unexpected throw + non-AccessDenied SocketException → true).
- Bindability НЕ кэшируется: no cache field in PortAllocator; probe per ReconfigureCore (RouterService.cs:563–565); probe-call counters prove per-decision probing (RouterServicePortTests.cs:47 pass 1 ==1; :155 second apply no growth; :280 ≥2 after inversion).
- Probe строже потребителя: ExclusiveAddressUse=true (PortAllocator.cs:49).
- Минимальный diff shared-файлов: R1 = one property + 3 comment lines (RouterService.cs:389–392, grep-verified :392); R2 = design §5.3 sketch verbatim (RouterService.cs:554–581, read-verified); PortStartup R3 one-liner (:44, package :647–651) + R4 ×5 one-liners (package :637/:664/:690/:749/:768).
- Russian user-facing strings: R2 logs (RouterService.cs:572/:578–579), terminal message (PortAllocator.cs:115), Telegram IOException (TelegramService.cs:59) — all Russian.
- Diagnostics interpolate live constants (builder Q3): terminal message interpolates HighLo/HighHi/Tier1Budget/Tier2Budget/WideLo/Tier3Budget (PortAllocator.cs:115–117); tests pin "100"/"300"/"netsh"/Attempts==500 (PortAllocatorTests.cs:177–183); R2 and Telegram messages interpolate live ports and are asserted with live values (RouterServicePortTests.cs:80–81/:117–118/:199; TelegramPortPreflightTests.cs:29).

✅ **Task 0** — re-anchor table present and semantic (task-0 report :9–32); build green (:36–39). Baseline ⚠️ below.

✅ **Task 1** — API matches the plan's "Produces" signatures exactly (plan :86–94): AvoidedRanges/IsAvoided/IsBindableTcp(probe seam)/NextCandidate(rng)/BindTcpUdpStaged(+Core with tier-candidate + bindUdp/startTcp seams)/BindTcpPickerFallback(attempts = PortStartup.FallbackAttempts — step-0 located the constant, PortStartup.cs:102, instead of a literal 10; better than spec draft). Tier budgets 100/100/300 (PortAllocator.cs:93–97). Tier-3 outer ×3 wrap — the plan-mandated option (plan step 7), BindTcpUdpCore body untouched; pinned allocator tests green (43/43, task-4 report :50–56). 19 tests = reported count (recounted from package :1308–1545).

✅ **Task 2** — old condition preserved exactly: `owner != 0 && !selfOwned` ≡ De Morgan of `owner != 0 && (!core.Running || owner != core.Id)` (RouterService.cs:559/:564); probe joins strictly as third disjunct guarded by `!selfOwned` (:565); keepCurrent branch = design §5.3 sketch verbatim (:568–573); two log variants (:577–579). Decision matrix (a)–(g) all present (RouterServicePortTests.cs, 7 tests) incl. Review Focus #1 → (g) re-probe + port change (:253–288) and #2 → (f) dead ListenPort not kept (:212–247). Focused check (risk: case (d) vacuous if a second apply short-circuits): SetVpnAsync (RouterService.cs:419–443) ALWAYS calls ReconfigureInternal — the fingerprint short-circuit lives only in EnsureRunningAsync (:340), and `reserved` (:555–557) does not contain SocksPort/ListenPort → (d) genuinely exercises the selfOwned path. Not vacuous.

✅ **Task 3** — Telegram: preflight after the owner check (TelegramService.cs:57–58 owner → :59 probe), IOException with the exact pinned text, NO reallocation (§9-Q3), BindableProbe seam added as plan-authorized (:42, lambda form; CS0123 empirically found and documented, task-2 report :38–43). Tests assert process-not-started + no telegram.json + live port (:18–31) and check-ordering regression (:43–64). Tor: probe as third disjunct, old condition preserved. Focused check (risk: TorService.cs untracked → no diff hunk in package): grep confirms TorService.cs:66 (internal seam), :71–72 (`SocksPortNeedsReallocation` = `port<=0 || Owner!=0 || !BindableProbe(port)`), :302 (call site). The method extraction is a documented testability ruling (§7.7: condition unreachable via StartAsync — worker gated by real tor.exe); semantics identical to the design §5.3 sketch.

✅ **Task 4** — R3 → `PortAllocator.BindTcpPickerFallback()` with C5-asymmetry comment (package :647–651); R4 ×5 verified in diff (package :637/:664/:690/:749/:768). Routing: FreePort candidate → NextCandidate (OpenVpnService.cs diff, package :850); FreeTcpUdpPort → staged (:868); CorporateDnsGuard.Bind → staged (:992, ×20 loop + excluded filter unchanged); GatewayLease.Bind → staged (:1086); SocketStartup:32 → NextCandidate — focused check (risk: untracked, no hunk): grep confirms SocketStartup.cs:32. Comment-only raw-allocator note present (package :745–747). Review Focus #5 wiring: all production sites accounted for.

✅ **Task 5** — Final gate independently verified on disk (%TEMP%\opencode\phase3-final-gate.log:14): «Пройден! : не пройдено 0, пройдено 2299, пропущено 0, всего 2299, длительность 16 m 37 s»; blame collector «Все тесты завершены»; focused check (risk: warnings/noise in gate output): Select-String for warning/error across the whole log → zero hits (pristine; the 2 pre-existing xUnit warnings are compile-only and outside phase-3 files). Acceptance mapping table present (task-5 report :24–34). Focused check (risk: findings.md §2 not updated = acceptance 3 missed): findings.md:139–142 phase-3 header note, :164 new PortAllocator row (tiers + full call-site list), :174 FreeTcpUdpPort→staged, :165–170 avoidance notes; line-refs spot-checked accurate (RouterService.cs:392 ✓, TelegramService.cs:42/:59 ✓, TorService.cs:66/:71/:302 ✓, SocketStartup.cs:32 ✓). vm-smoke.ps1 delivered covering design §7 a–d (package :2012–2212).

✅ **§9 controller decisions** — Q1 keepCurrent ON: implemented (:568–573) and tested ((e) kept, (f) dead-port rejected). Q2 Discord-avoidance at ALL sites: all 5 R4 sites + FreePort + staged tiers 1/3 verified. Q3 Telegram clear error without reallocation: exact text, IOException, tested.

✅ **§10 builder resolutions** — Q1 absolute green + one re-run per flake: applied to all three episodes, each red got exactly one confirming re-run, final gate absolute green without re-run. Q2 VM-smoke controller-owned: script delivered as the plan deliverable; execution correctly deferred. Q3 constants re-derived at step 0 (re-anchor table) + diagnostics interpolate live constants (verified above). Q4 green-build precondition: task-0 build check (report :36–39).

⚠️ **VM-11 smoke execution pending** (controller-owned, §10-Q2) — acceptance criterion 5 «Проверено на хосте с воспроизведённым конфликтом» stays OPEN until the controller runs it. Judgment: acceptable, not an implementation failure — unit-green precondition is met (final gate), script content matches §7 a–d, and the handoff is explicitly flagged rather than silently skipped.

⚠️ **NO-COMMITS** (HEAD=a734681 unchanged) — attested in the package header and task-5 report :3–4; not re-verifiable without git commands (excluded by review rules). Cannot verify from diff.

⚠️ **Baseline did not complete** — task 0's baseline run was interrupted at 1560 passed / 0 failed by the T10 hang-dump (task-0 report :46–58); the flake was confirmed by an isolated single-test re-run (5 s pass) rather than a full-suite re-run. Judgment: acceptable — the absolute-green exit contract was instead carried by the task 1/2/4/5 gates (each 0 failed; arithmetic 2267+19=2286, +7=2293, +6=2299 is consistent), so no hidden regression could survive; but this is looser than the plan's literal «baseline 2267/2267» expectation and was documented, not hidden.

⚠️ **RouterService.cs diff mixes earlier work orders** (package caveat :4) — phase-3 R1/R2 hunks cross-checked against the task-2 report; all match (R1 :389–392, R2 :554–581). Other files' diffs likewise include pre-phase-3 changes; phase-3 attributions in reports were confirmed at every hunk named.

❌ — none. Every file in the plan's File Structure appears in the package or was content-verified by a focused check (TorService.cs / SocketStartup.cs: untracked → listed as no-diff entries, content grep-confirmed; findings.md §2: read from disk).

**Reported concerns — reviewer judgments:** (1) VM-smoke pending — acceptable, controller-owned per §10-Q2, precondition met. (2) Three pre-existing host flakes (baseline T10 hang; task-3 #862 hang; task-3 re-run wheel-red) — acceptable characterization: all three live in tests that execute no phase-3 code (ProcessHost reader race; UI/WPF wheel delta), each red received exactly one confirming isolated re-run per Q1, and the final gate is clean. (3) Residuals (tier-2 OS-picker does not avoid the Discord range; C5 TCP-only asymmetry) — both design-sanctioned (§5.2 «принято как residual», §5.4 [CALL C5]) and both commented in code (PortAllocator.cs:95–96/:120–122; PortStartup.cs R3 comment). Correctly handled, not defects.

### Strengths

- Old condition preserved with mathematical exactness (De Morgan equivalence, RouterService.cs:564), probe strictly additive as a third disjunct; short-circuit ordering is verified by probe-call counters ((c)/(d): probeCalls==0), not assumed.
- Staged-allocator tests pin the mechanism, not just outcomes: candidate-source call budgets asserted exactly (100/100/300, Attempts==500 — PortAllocatorTests.cs:177–183), later-tier non-invocation on SRE asserted per tier (:190–210), same-number TCP+UDP pair semantics checked (:66/:89).
- Diagnostics-consistency is real and test-pinned: terminal message is built from tier constants, tests would fail on a hardcoded rewrite; R2/Telegram messages interpolate live ports and tests assert the live values.
- New code confined to PortAllocator.cs (~152 lines, the plan's «одна ответственность»); raw allocators and BindTcpUdpCore untouched (pinned tests green); production routing is one-liners only.
- Honest, self-correcting reporting: CS0123 found empirically and propagated as a ruling to Tasks 3–4; the vm-smoke BOM bug was found and fixed by the implementer; task-3's report corrects its own earlier wording after controller-verified hang diagnostics; flakes characterized with re-runs instead of waved off.
- Gate arithmetic chain consistent across absolute-green runs and independently confirmed: final gate log on disk shows 2299/2299, 0 failed, 0 skipped, zero warning/error lines.
- findings.md line references spot-checked and accurate — the port map (acceptance 3) genuinely matches the code.

### Issues

#### Critical

None.

#### Important

None.

#### Minor

1. **PortAllocator.cs:97,107–117** — `Tier3Rounds = Tier3Budget / CoreBudget` is an integer division with a `null!` terminal dependency. If a future edit sets Tier3Budget to a non-multiple of 100, tier 3 silently under-runs its stated budget while the message still interpolates the constant (exactly the builder-Q3 drift class); if Tier3Budget < CoreBudget, Tier3Rounds==0, `last` stays `null!` and the terminal throw path NREs instead of raising PortCollisionException. Current constants (300/100=3) are exact, so this is latent. How: ceiling division plus a `last ??` fallback (or a const-compatibility assertion/comment).
2. **vm-smoke.ps1:12 vs :33** — header promises evidence as `vm-smoke-<item>-<timestamp>.log (+ snapshot-файлы)`, but Write-Evidence appends everything to a single `vm-smoke-latest.log`; the controller's evidence-capture plan cites the header. How: align the comment with the implementation or implement per-item files.
3. **vm-smoke.ps1:162–181** — item (d) checks convergence and records wall time, but design §7d also expects «10808 используется как configured» (not checked) and «новых логов нет» (downgraded to a non-blocking WARN at :175–177). Defensible leniency for a smoke script, but a deviation from the spec's strictest expectation on the stock-host item. How: either check 10808-in-use or record the deviation in the script header.
4. **findings.md:162–174** — the plan asked for a «allocated-by» column; §2.2 keeps the «Вызовы» column and carries the allocated-by substance there plus phase-3 rows. The plan's three substantive requirements (FreeTcpUdpPort→staged :174; new PortAllocator row :164; avoidance notes :139–142/:165–170) are all present — form-only deviation.
5. **TelegramService.cs:1** (package :455) — a UTF-8 BOM was added to the first line where HEAD had none (visible as the я╗┐ prefix). Functionally inert for Roslyn; diff noise of the same class the vm-smoke report had to fix for PS 5.1. How: harmless; strip if the project standardizes BOM-less sources.

### Assessment

**Task quality:** Approved

**Reasoning:** Every plan requirement and §9/§10 decision is present and evidence-backed — verified against the diff or by one focused check per named risk (Tor/SocketStartup wiring, case-(d) vacuity, findings.md §2, gate-log cleanliness) — with zero Critical/Important findings; the three reported concerns are each properly justified (VM-smoke execution is controller-owned and correctly flagged open, flakes are pre-existing and re-run-confirmed, residuals are design-sanctioned and commented). The Minor items are polish: a latent constant-coupling trap in tier-3 budgeting and smoke-script/documentation nits.
