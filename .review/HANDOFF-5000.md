# HANDOFF: Discord «5000 пинга» — полное описание проблемы для продуктового фикса

> Документ для агента, который решает проблему **на уровне NetCat** (раз и навсегда, на других ПК без ручных твиков Windows).
> Контекст сессии: `.review\FIX-LOG.md` (секция «Discord «5000 в голосовой панели»», ~строки 246-291) и `.review\FIX-PLAN.md` (T1-T25).

## 1. Симптом (пользовательский опыт)

- В голосовом канале Discord пинг в панели статуса голосового звонка **подскакивает до 5000 ms и СТОИТ** — не возвращается, пока пользователь не перезайдёт в канал (или не сбросится voice-процесс Discord).
- Частота: примерно каждые 10-30 минут (зависит от хоста).
- 5000 = потолок «нет ответа» у Discord RTC (таймаут медиа-RTT), а не реальный пинг.
- Прямая цитата юзера (затребование продукта): *«блять, я тебя просил исправить эту проблему чтобы мне не приходилось каждые 10 минут перезаходить в канал… я просил тебя исправить проблему, так сука сделай это»* + позднее: *«вносить собственные настройки в windows других пользователей я запрещаю, поэтому проблема должна быть решена на уровне netcat»*.

## 2. Окружение, где воспроизведено

- Windows 11 (NT 10.0.26200), хост с Hyper-V (VM11), WinNAT/HNS (Running, Manual). **Дефолтный** dynamicport 49152/16384 (после отката netsh-сжатия 16:38).
- NetCat (elevated, TUN) + sing-box (несколько дочерних) + WinDivert/winws (zapret).
- Discord: main-window PID и **отдельный voice-процесс** (переживают рестарты NetCat).
- Маршруты: воспроизводилось **и на Discord=Vpn** (Амстердам), **и на Discord=Zapret** (direct RU-эдж через WinDivert). Текущий рабочий конфиг юзера: YouTube=Vpn, Discord=Zapret.

## 3. Цепочка root cause (установлена полностью)

1. **Windows runtime-резервирует чанки портов** внутри динамического диапазона (WinNAT/HNS). Два вида: (a) видимые в `netsh show excludedportrange` (чанки ~100 портов, managed); (b) **невидимые** runtime-резервации (dead-block 62473-64356 — явные bind в него падают, но в excludedportrange его нет). ★ **MOVING TARGET**: HNS периодически перевыделяет/передвигает резервации (порт падал в 19:40, а через 10 минут на нём bind уже OK).
2. **Эфемерный пикер Windows** (последовательный курсор) **обходит excludedportrange-зоны и живых листенеров, но НЕ обходит runtime-резервации** → когда курсор заходит в зарезервированный чанк → `WSAEACCES (10013)` на `bind(:0)`. Бёрст = 4-10 отказов подряд за 1-2 секунды.
3. EACCES бьёт в **два места**:
   - **Go-side (sing-box)**: (a) исходящие диалы — source-bind `dial tcp 127.0.0.1:0 -> X:443: bind forbidden`; (b) per-UDP-association `listen udp 127.0.0.1:0` (vpn-return inbound). **В Go ретраев нет** — sing-box не конфигурится на retry.
   - **NetCat-side**: `GuardedVpnGateway.RunUdpRelayAsync` (src\NetCat.Network\GuardedVpnGateway.cs:663-674) — **single-shot** `new UdpClient(new IPEndPoint(IPAddress.Loopback, 0))`, catch → лог UDP_RELAY_FAILED → return null. **Без ретрая** — в отличие от TCP-стороны того же файла: `AcquireLoopbackTcp`/`TryAcquireTcpPort` (:703-748) имеют цикл `MaxPortAttempts` + лог VPN_PROBE_PORT_ATTEMPT result=RETRY + `VpnEndpointCircuit.ReserveProfilePort(port)`. ★ За день NetCat-сторона НЕ упала ни разу (UDP_RELAY_FAILED=0 в diagnostic.log) — но это латентный дефект того же класса.
4. Бёрст EACCES **убивает Discord RTC медиа-ассоциацию** (UDP-поток умирает). Эпизодически смерть бывает «тихой» (эпизод #1: bindErr=0 в момент drop — возможно ICE/media-server событие) → фикс только от EACCES покрывает не все смерти.
5. **Discord RTC не делает re-ICE сам** (лёг в stuck) → панель висит на 5000 indefinitely.
6. **Рекавери (проверено, лестница nudge-ов)**:
   - ✓ **rejoin канала юзером** (эпизоды #1, #4);
   - ✓ **kill voice-процесса Discord** (`Stop-Process -Id <voice-pid>`; Discord пересоздаёт его сам → свежий медиа-стек → принудительный re-ICE; эпизод #5: 5000 → 124 → 59-60 мс БЕЗ перезайда);
   - ✗ рестарт sing-box (RECONCILE Converged, voice всё равно 5000);
   - ✗ рестарт winws (ZAPRET_PROCESS started, voice всё равно 5000);
   - ~ переключение маршрута Discord Vpn↔Zapret (эпизод #2: 61 мс, но атрибуция «rejoin vs toggle» неоднозначна).

## 4. Доказательства — 5 эпизодов (2026-12-12, diagnostic.log + UIA-мониторы)

| # | Время | Путь | Отказы | Рекавери |
|---|---|---|---|---|
| 1 | 18:22:59 | Discord=Vpn | тихий drop + бёрсты ×6 `listen udp bind forbidden` (18:23:48, 18:24:42) | rejoin → 53 мс |
| 2 | 19:29:22 | Discord=Vpn | бёрст ×10 (порты 50431-50453) + WATCHDOG_STUCK_DIAL strike=1/3 | rejoin не помог; сменен маршрут на Zapret (19:30:44) → 61 мс |
| 3 | 19:34-19:35 | Discord=Zapret | `dial 51440 bind forbidden` ×7 + `dial 60106` ×4 | voice не упал (non-critical) |
| 4 | 19:40:04-06 | Discord=Zapret | ×4 `dial udp 127.0.0.1:52580/59914/51683/62211 connect forbidden` + 19:43:03 ×8 bind forbidden (51885-51928) | stuck ~5 мин → rejoin → 54 мс. ★ Все «упавшие» порты через 10 мин биндились OK = moving-target |
| 5 | ~19:47:03-04 | Discord=Zapret | ×2 `dial tcp 127.0.0.1:51440 bind forbidden` | stuck 35+ мин → **kill voice-процесса → 124 мс** (sing-box/winws рестарты НЕ помогли) |

Инструменты наблюдений (репо-root, оставлены): `voice-ping.ps1` (читает VOICE-PANEL элемент: Text в окне Discord, BoundingRectangle.Y>1200, regex `^\d[\d.,\s]*\s*ms$`), `voice-watch.ps1/.log` (30×20с образцов + счётчик bindErr). **Ловушка UIA**: в окне Discord НЕСКОЛЬКО элементов «N ms» — серверный пинг и голосовой; монитор без фильтра Y>1200 читал НЕ тот элемент (показывал 61-66 мс при реальных stuck-5000).

## 5. Что починило ЛОКАЛЬНО (не переносимо — ограничение юзера)

- **Перенос динамического диапазона** (20:0x, UAC): `netsh int ipv4 set dynamicport tcp/udp start=10000 num=39152` → диапазон 10000-49151. Зона HNS-резерваций (50000-64356 = 87% старого диапазона) стала для пикера недостижимой; внутри новой зоны — 0 excludedportrange, 11 листенеров (пикер их обходит).
- Результат: **200/200 проб bind OK** (tcp+udp), **ноль bind/forbidden ошибок с 19:47** (до переноса — бёрсты каждые 10-20 мин), voice-watch 11 мин: **59-60 мс на всех 30 образцах, 0 spike-ов, bindErr=0**.
- Ранее на том же хосте: откат netsh-сжатия диапазона на дефолт 49152/16384 (16:38) — port-picker BAD 71%→1.7%; рестарты winnat/hns (HNS переписал резервации как excluded-чанки).
- ★ **Юзер запрещает твики Windows на других ПК** → на дефолтном Windows (49152/16384 + moving HNS-резервации) проблема должна решаться **кодом NetCat**.

## 6. Кандидаты продуктового фикса (для агента)

1. **Ретрай UDP-relay bind** (дешёвый, паттерн уже в файле): `RunUdpRelayAsync` (GuardedVpnGateway.cs:663-674) → цикл по образцу `TryAcquireTcpPort` (:737-748, MaxPortAttempts + лог RETRY + ReserveProfilePort). Устраняет латентный NetCat-side дефект класса.
2. **Go-side (sing-box) устойчивость к EACCES**: диалы и per-association udp-listen'ы sing-box биндятся без ретрая, в конфиг не выразить. Варианты: (a) изучить sing-box-настройки источника портов; (b) снизить churn эфемерных биндов (архитектура vpn-return inbound); (c) компенсировать на уровне детекции (п.3).
3. **Детекция + авто-nudge (watchdog)** — главный кандидат, т.к. покрывает и «тихие» смерти: у NetCat уже есть машина WATCHDOG_STUCK_DIAL (diagnostic.log; strikes=1/3, reason=30min-quiet — StuckDialDetector, см. FIX-PLAN T11/T12/T16). Расширить: детект «медиа-столл» → nudge. Лестница nudge-ов (доказано): voice-process kill Discord РАБОТАЕТ, рестарты sing-box/winws — НЕТ. Generic-продуктовый nudge требует исследования (что NetCat может дернуть: TUN-path rebuild? ping-зонд медиа-пути? notification юзору с одной кнопкой?).
4. **Реестр lease-портов**: NetCat знает свои «плохие» порты (наблюдаемые EACCES + `netsh show excludedportrange` на старте) и обходит их при собственном выборе портов (паттерн GuardedVpnPortLease/ReserveProfilePort уже есть).
5. **Дизайн T25 как референс** (.review\FIX-PLAN.md, T25): классификация bind-отказа через .NET `SocketException.SocketErrorCode == AccessDenied` (код, не локаль-текст), 1-2 быстрых ретрая → фолбэк (gvisor был counter-based, НЕ дефолт). Подход переиспользуем.
6. **Стартовый port-map зонд**: на reconcile пробовать N bind(:0); высокая доля отказов → лог + адаптация (lease-стратегия / уведомление). Дёшево, даёт телеметрию «на других ПК».

## 7. Acceptance criteria

- На ПК с **дефолтным Windows** (без netsh-твиков, Hyper-V/HNS присутствует): stuck-5000 не требует ручного вмешательства юзера (авто-recovery ИЛИ ноль смертей за сессию).
- Без регрессов: youtube через VPN <1с (200), голос <150 мс, port-picker BAD <5%, TUN Healthy.
- Evidence-дисциплина FIX-LOG: на каждое изменение (Files | Test | Result).

## 8. Ключевые файлы

- `src\NetCat.Network\GuardedVpnGateway.cs` — :663-674 RunUdpRelayAsync (single-shot bind), :703-748 AcquireLoopbackTcp/TryAcquireTcpPort (retry-паттерн), :755 GuardedVpnPortLease.
- `src\NetCat.Engine\SingBoxConfig.cs` — генерация router.json (маршруты :196 youtube, inbound'ы, outbound'ы; :52-64/164/232/241 vpn-wiring).
- `src\NetCat.Engine\RuntimeCoordinator.cs` — RECONCILE-генерации, zapretRoutesActive (:708).
- Watchdog: StuckDialDetector / WATCHDOG_STUCK_DIAL (RouterService/RuntimeCoordinator; FIX-PLAN T11/T12/T16).
- `.review\FIX-LOG.md` — секция «5000» (~246-291): полный evidence-пакет, host-фиксы, эпизоды #1-#5, root-fix, верификация watch-ем.
- `voice-ping.ps1`, `voice-watch.ps1` (repo root) — инструменты мониторинга голосовой панели.

## 9. Состояние на момент handoff

- NetCat 54304 (elevated), sing-box ×4 (18828/29936/13104/23252), winws 85784 (ALT10), Discord main 47564 (voice-панель 59-60 мс), voice 56588/62160.
- Конфиг юзера: **YouTube=Vpn** (Амстердам, 200/0.86с) + **Discord=Zapret** (RU-эдж, 59-60 мс) — выбор юзера 19:30:44.
- Локальный host-фикс этого хоста: dynamicport 10000/39152 (ОСТАЁТСЯ на этом хосте; на других ПК его нет).
- Git: branch codex/servers 10 ahead (pre-existing), T1-T25 uncommitted, no-commits policy, finishing = keep/no-merge.