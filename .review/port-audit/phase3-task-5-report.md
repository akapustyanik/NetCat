# Phase 3, Task 5 — Финальный гейт + acceptance verification + port map + VM-smoke скрипт

Дата: 2026-12-18. HEAD: a734681 (NO-COMMITS — проверено `git log`/`git status`: все артефакты фазы 3
untracked/modified в scope, ни одного коммита).

## Step 1 — Финальный full-suite гейт (builder Q1)

Команда (точно по плану): `dotnet test tests/NetCat.Tests --blame-hang --blame-hang-timeout 900000
2>&1 | Tee-Object $env:TEMP\opencode\phase3-final-gate.log`
Лог-артефакт: `%TEMP%\opencode\phase3-final-gate.log`.

**Результат: 2299 passed / 0 failed / 0 skipped (16m37s) — АБСОЛЮТНЫЙ GREEN, re-run не потребовался.**

Blame-коллектор: «Все тесты завершены» — hang/crash не было (learnings Task 3/4: детекция сработала,
инцидентов нет). Арифметика: 2299 = baseline-референс 2267 + 32 новых теста фазы 3
(19 PortAllocatorTests + 7 RouterServicePortTests + 2 TelegramPortPreflightTests + 4 TorPortProbeTests).
Pre-existing warnings (ReviewFixesTask15/19Tests) — те же 2, не из файлов фазы 3.
Лог-артефакт подтверждён на диске: `%TEMP%\opencode\phase3-final-gate.log`.

**Task 5 — DONE. Phase 3 (Task 0→5) — COMPLETE.**

## Step 2 — Acceptance verification (§5.8 design + план «Acceptance Criteria Mapping»)

| Критерий | Evidence (unit) | Evidence (VM-smoke) | Evidence (code review) |
|---|---|---|---|
| (a) Аудит иерархии портов | — (audit-фаза завершена до фазы 3) | — | `findings.md` на диске (§0-§8 + приложение) |
| (b) Документ «что на каком порту» = код | — | — | `findings.md` §2 обновлён в Task 5: колонки allocated-by, PortAllocator-строка, phase-3-пометки, исправленные line-refs (проверены grep'ом) |
| (c) Все конфликт-риски | Task 1: staged tiers/SRE-propagation/fail-open (PortAllocatorTests 19); Task 2: decision-matrix a–g incl. TOCTOU re-probe + dead-ListenPort (7); Task 3: Telegram clear error + Tor trigger (6) | a/b/c пункты | design §5.6 failure modes ↔ тесты маппятся 1:1 (отчёты задач 1–3) |
| (d) Постоянное исправление В КОДЕ | гейты: Task 1 2286/2286; Task 2 2293/2293; Task 3 2298/2299+flake(3/3 isolated); Task 4 2299/2299; финальный гейт — ниже | d пункт | `PortAllocator.cs` + R1/R2 + preflight/probe + wiring (9 точек, grep-подтверждено) |
| (e) Discord-udp наблюдение | `NextCandidate_200Draws_NeverAvoided_InHighRange` (200 draws ∉ [50000,50100]); `IsAvoided_CoversDiscordRangeInclusive` | пункт c (controller) | `PortAllocator.AvoidedRanges` — avoidance в коде, не в ручных host-exclusions |
| Ядро стартует независимо от dynamic range хоста | probe range-agnostic (bind конкретного порта); tier 1 [49152,65536) вне сжатого диапазона | пункт b (controller) | `IsBindableTcp`/`NextCandidate` — decision-matrix + PortAllocatorTests |
| Фикс-порт в reserved-блоке → детект+рекавери (без тихого Degraded) | Task 2 matrix (b)(e)(f)(g) + лог-тексты; Task 3 Telegram IOException/Tor-триггер; Task 1 terminal-сообщение с tier-диагностикой | пункт a (controller) | R2-блок RouterService :563-582; TelegramService :59; TorService :71/:302 |
| Без ручного host-tuning | — | пункт d (controller) | grep «netsh» по src: 2 вхождения — комментарий + hint-текст в terminal-сообщении (сабпроцесса нет); ноль elevation/служб в PortAllocator (только bind) |
| Проверено на хосте с воспроизведённым конфликтом | — | VM-11 smoke — controller-owned (builder Q2), ПОСЛЕ unit-green | скрипт доставлен: `.review\port-audit\vm-smoke.ps1`; evidence → `.review\port-audit\evidence\` |

## Step 3 — Port map update (findings.md §2) — acceptance 3

Выполнено: §2.1 (строки 10808/1443 — probe-first/preflight-пометки), §2.2 (новая строка `PortAllocator`;
обновлены BindTcp/BindTcpUdpCore/BindTcpUdp/BindLoopbackUdp/ConnectLoopbackAsync/SocketStartup/
Distinct/FreePort/FreeTcpUdpPort — стратегия/fallback/вызовы/line-refs по текущему коду, верифицировано
grep'ом якорей). Phase-3-пометки в шапке §2. Все changed line-refs перепроверены по дереву.

## Step 4 — vm-smoke.ps1

Доставлен: `.review\port-audit\vm-smoke.ps1` (11262 байта, UTF-8 **with BOM** — PS 5.1 `-File` на VM
читает BOM; без BOM файл парсился с 18 ошибками из-за ANSI-чтения кириллицы — исправлено, tokenizer:
0 ошибок). Пункты a–d по design §7:
- a) netsh exclusion 10808 → старт → лог «зарезервирован системой…» + Converged + 10808 не слушается +
  нет FATAL-цикла → снятие исключения → рестарт → возврат на 10808 (configured-first);
- b) сжатый dynamic range 10000/39152 → ядро стартует → revert на дефолт 49152/16384;
- c) UDP exclusion [50000,50100] → Converged → `Get-NetUDPEndpoint`: нет UDP-сокетов NetCat/sing-box
  в диапазоне → cleanup;
- d) стоковый хост без инъекций → Converged + wall-time + отсутствие unexpected recovery-логов.
Все netsh-инъекции — store=active (non-persistent), cleanup в finally-блоках; elevation только для
тестовой инъекции (VM). Исполнение — controller (builder Q2) после unit-green; evidence →
`.review\port-audit\evidence\`.

## Rulings / Notes

1. Финальный гейт — команда точно по плану (`--blame-hang`, без `--blame`): плановый контракт важнее
   diagnostic-удобства; hang-детекция в команде присутствует (learnings Task 3 учтены).
2. Остаточные raw random-диапазоны вне R4 (GuardedDirectGateway:156 ephemeral-source-port,
   NetworkResourcePressure, OpenVpnDestinationDns) — scope-ruling Task 4 (plan R4-список исчерпывающ;
   avoidance таргетит listener/internal-порты).
3. `.superpowers\sdd\...\progress.md` (мастер-леджер) — controller-managed, не писан (по контракту).