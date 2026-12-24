# Stuck-Dial Session Report — 2026-12-12 (финальный)

## Симптом

Discord-голос (десктоп, канал «Сортир», сервер Down_Town): пинг-индикатор
периодически застывает на **5000 мс**; лечится перезаходом в канал или
перезапуском NetCat. Наблюдался вечер 11.12 и всю ночь/утро 12.12.

## Диагноз (цепочка)

**Корень: Windows ephemeral-пути портов 49152-65535 на ~11% покрыты
исключениями Hyper-V/WinNAT** (`netsh int ipv4 show excludedportrange`,
в т.ч. монолитный блок 61099-62398 = 1300 портов). Любой bind
ephemeral-порта с шансом ~11% получает WSAEACCES
«forbidden by its access permissions». Три семейства ошибок sing-box:

1. **dial tcp 127.0.0.1:{guardedPort}: bind forbidden** — GuardedVpn-диалы
   (847/1914 forbidden за 12ч); волны до 1035/мин (06:13).
2. **listen udp 127.0.0.1:0: bind forbidden** — return-path (vpn-return),
   эфемерные UDP-bind'ы.
3. **listen tcp4 172.29.255.1:0: bind forbidden** — TUN-stack bind
   (wintun IP) → sing-box FATAL → tun-ready-timeout (×9 за сессию).

Застрявший голосовой flow (pinned source port в excluded range) не
переподключается сам → индикатор 5000 замирает.

**Корреляция волна↔5000 подтверждена 5 раз**: 20:47 (55/250), 21:13 (50),
04:51 (84/мин), 06:13 (1035/мин), 12:50 (116/мин).

## Фиксы (эта сессия; branch codex/servers, 10 commits ahead main)

### 1. Watchdog stuck-диалов (4 коммита 5439829..75dc480 + 20 тестов)

`StuckDialDetector` (матчер `dial tcp 127.0.0.1:{port}`+`bind`+`forbidden`,
скользящее окно 60с, порог ≥40) → `StuckDialWatchdog` (cooldown 10 мин,
окно оценки X=3 мин, 3 страйка → терминальный стоп + уведомление, сброс
страйков 30 мин тишины, `_gate` lock) → хук `core.Line` →
`RequestReconcile(StuckDialWatchdog)`.

**Живой прогон**: 06:01:04 и 06:13:39 — срабатывания на СТАРОМ билде
(no-op баг, см. ниже); 06:24:38 / 06:34:57 / 06:55:27 — на НОВОМ билде
(91064) — 3 реальных рестарта, но волны возвращались (структурные 3.3%
отказов) → страйки 1/2/3 → **терминальный стоп 06:58:46** (ruling #2).

### 2. No-op fix — a734681

Живой smoke поймал баг: RECONCILE trigger=StuckDialWatchdog завершался за
106 мс БЕЗ рестарта — planner выдавал пустой план (RunningHealthy + нет
changes) + fingerprint-skip в EnsureRunningAsync. Фикс (3 правки):
`forceMainRouterRestart` флаг в RuntimePlanner.CreatePlan (только для
StuckDialWatchdog) + инвалидация `activeConfigFingerprint` в onRecover +
wiring в RuntimeCoordinator. Тест `ForceMainRouterRestartEmitsStartAction`.
**Верифицировано live**: 06:24:38 gen=9 → `Running -> Starting` (настоящий
рестарт).

### 3. netsh-диапазоны (root-cause рычаг)

- **fix1 (05:59)**: TCP 62473-65535 / UDP 62599-65535 → отказы 11% → 3.3%.
- **fix2 (14:10:46)**: TCP **64821-65535** (715 портов, ноль исключений) /
  UDP **62699-65535** (2837, ноль исключений в списке).Bind-тесты: TCP 0/20
  отказов (порты 64838+), UDP ephemeral 65112+ OK.

**Эффект**: dial-семейство = **0 после 14:10** (было 116/мин на пике);
55354 (GuardedVpn listener, PID 91064) — ESTABLISHED-соединения с source
портами 648xx (чистый диапазон) ✓.

## Финальное состояние (14:16)

- **VPN подключён** (tun-ready 14:10:10), TUN healthy (TUN_OBSERVE все True).
- **Discord ping = 47 мс** (индикатор «N ms» в call-info; 5000 исчез).
  Rejoin выполнен через UIA (disconnect+click «Сортир»).
- sing-box 14692 (14:07:36) + 33644 (14:10:05) живы; winws 97776.
- **listen-udp хвост**: 14:11=24, 14:13=9, 14:14=7 /мин — затухает
  (остаточные ретраи до fix2). Скрытая аномалия: explicit UDP 62700-64000 =
  EACCES при пустом списке исключений (65000+ OK) — вероятно, скрытая
  резервация; monitor.

## Остаточные решения

1. **Watchdog в терминальном стопе** (3 страйка) — до перезапуска NetCat.
   С fix2 волны исчезли → watchdog спит. Риск: новая патология не
   поймается без перезапуска. Опция: перезапуск NetCat (blip ~10с) для
   пере-взвода.
2. **Matcher-extension (listen-udp семейство)** — отложено; после fix2
  хвост затухает → вероятно moot. Если хвост закрепится — одна правка
  (добавить `listen udp` + guarded-порт в матчер).
3. **Finishing menu**: merge back to main / push+PR / keep branch — открыт.
4. **Scratch cleanup** (после menu): ui-*.ps1/out, netsh-*.ps1, restart_fix.ps1,
   deploy_smoke.ps1, phtest_full13*.out, publish_fix.out, netsh-fix2.out.

## Хронология ключевых событий

| Время | Событие |
|---|---|
| 11.12 20:47-21:33 | волны 55/50/39 ↔ 5000 (диагноз) |
| 12.12 04:51 | волна 84/мин, само ушла |
| 05:30 | watchdog-билд 97316 задеплоен |
| 06:01, 06:13 | watchdog сработал 2× (no-op баг) |
| 06:21 | фикс-билд 91064 (a734681) |
| 06:24, 06:34, 06:55 | 3 реальных рестарта → страйки → стоп 06:58:46 |
| 12:41-13:40 | волны 116/95/81/мин — watchdog мёртв (не untreated) |
| 14:07-14:10 | TUN FATAL ×5 → toggles → tun-ready 14:10:10 |
| 14:10:46 | fix2 (чистые диапазоны) |
| 14:15 | dial=0; listen-udp хвост 24→7 |
| 14:16 | Discord ping 47 мс ✓ |