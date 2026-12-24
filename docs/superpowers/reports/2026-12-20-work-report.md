# Отчёт о проделанной работе — хендофф для финального ревью

Дата: 20.12.2026. Репозиторий: D:\MyNetCat_v1.0 (HEAD a734681, дерево «грязное» ~462 файлов — норма для этого проекта; git-коммиты не делались по требованию пользователя).

Назначение документа: самодостаточная передача контекста внешнему ревьюеру (gpt 6.2 sol) для финального ревью и доработки.

---

## 1. Задача: Tor не запускается в VM — ВЫПОЛНЕНО (вердикт TOR_READY)

**Корень проблемы (три части):**
1. *Среда*: региональный DPI блокирует эндпоинты Tor во временных окнах (минуты) — однократный каскад транспортов промахивается навсегда.
2. *Код*: встроенный meek-мост содержал `utls=HelloRandomizedALPN`, который CDN-front отвергает с `tls: illegal parameter` → бутстрап детерминированно вставал на 20%.
3. *NET-6b*: пауза ретрая (180 с) считалась в общий бюджет каскада (BootstrapAttemptLimit=6 мин) → каждый retry-каскад гильотинировался на ~60 с, meek не получал честного окна.

**Фиксы (на диске, сессию агента ses_d6f40765dffek7jMZxytTpCrBB закрыта):**
- `src/NetCat.Network/TorService.cs:588` — `autoAttemptStarted=DateTimeOffset.UtcNow.Add(AutoRetryDelay)` (NET-6b); bounded-retry механизм L573-596 (5 ретраев); BundledMeek → BundledMeekBridges (L353).
- `src/NetCat.Network/TorConfiguration.cs:90-97` — новый `BundledMeekBridges` срезает `utls=`.
- Тесты: TorAutoBootstrapTests.cs +2 (retry + NET-6b регрессия, проверена в обе стороны), BuiltinTorFoundationTests.cs +1 (utls-strip), ReviewFixesTask17Tests.cs ×3 (MaximumAutoRetries=0).

**Живая проверка в VM11:** TOR_READY 06:31:07, bootstrap=100, stage=BundledMeek — meek забутстрапился за 51 с при открытом DPI-окне; 5 ретраев за ~35 минут поймали окно (старый бинарник на том же окружении ушёл в TOR_TERMINAL). Все три части фикса подтверждены вживую. Юнит-тесты агента: 372/372.

**Текущее состояние VM11:** там запущен ТЕСТОВЫЙ билд агента (NetCat PID 9476 + tor PID 10536, Tor Ready) с патчем `settings.dpapi` (RestoreConnectionsOnStartup=true, чтобы Tor авто-стартовал для testes) — патч будет сброшен моим деплоем (задача 4, см. §5).

---

## 2. Задача: WPF динамические списки (DnD) — ЗАДАЧИ 1-2 ВЫПОЛНЕНЫ

**Жалоба пользователя (дословно):** «порог переброса конфига вниз сейчас ниже чем вверх и конфиг охотнее при перемещении опускается ниже в списке» + «супер упрошенная визуализация конфига при его перетаскивании».

**Жалоба №1 (порог) — измерено, формула НЕ менялась:**
- Измерительный тест `YadroPriorityDragFlipThresholdIsSymmetric` (в наборе, зелёный): вверх 89px / вниз 88px при stride=88 — симметрично в пределах ±1px (граница `>=` против строгого `<`).
- Вывод: воспринимаемая асимметрия — перцептивная (плоский призрак без содержимого строки даёт слабую пространственную ориентацию, линия вставки частично под призраком). Формула `to` в `Preview` симметрична (проверено статически 4 раза + рантайм).
- Решение: жалоба закрывается фиксом №2 (улучшенная визуализация), guard-тест остаётся в наборе как регрессионный страж.

**Жалоба №2 (визуализация) — исправлено (вариант 1 утверждён пользователем):**
- Дизайн: `docs/superpowers/specs/2026-12-20-dnd-polish-design.md` (утверждён, «хорошо, реализуй первый вариант»).
- Реализация в `src/NetCat.UI/RuleDragController.cs`: плоская карточка (DrawingVisual + FormattedText-заголовок) заменена на **снимок реальной строки** (`RenderTargetBitmap` + `image.Render(row)`, до скрытия строки и сдвигов — порядок верный, один снимок на drag); lift 1.035 → **1.05** (~5% по просьбе пользователя).
- Важно: тень (DropShadowEffect) уже была в XAML (MainWindow.xaml:632/635, BlurRadius=16/ShadowDepth=4/Opacity=.42) — «упрощённость» была только в содержимом призрака.
- Тесты (+4 в `tests/NetCat.Tests/YadroPresentationTests.cs`): `Ghost_IsPixelSnapshotOfRow` (пиксельное сравнение с независимым рендером строки), `Ghost_HasDropShadow`, `Ghost_LiftScale_IsOnePointZeroFive`, + symmetry guard. TDD: RED (2 fail/1 pass) → GREEN (narrow 17/17).

---

## 3. Задача: стандартное состояние «из коробки» — ЗАДАЧИ 1-2 ВЫПОЛНЕНЫ

**Требование пользователя (дословно, уточнение):** «по умолчанию не включен VPN, включен режим TUN, и youtube и discord должны быть Через Zapret» + «он и должен висеть в воздухе пока не пользователь не включит zapret, делать автостарт сервисов, когда человек в первый раз запускает программу - плохо».

**Утверждённые дефолты** (дизайн: `docs/superpowers/specs/2026-12-20-default-state-design.md`; план: `docs/superpowers/plans/2026-12-20-default-state.md`): VPN off, TUN on, YouTube+Discord=«Через Zapret», режим «Весь трафик» (Global), переключатели поведения off; **никакого автостарта сервисов при первом запуске** (ZapretEnabled=false — включается только руками).

**Изменения в `src/NetCat.Core/Models.cs` (6 инициализаторов):**
- `Mode`: Rules → **Global** (~L142)
- `Fallback`: Direct → **Vpn** (~L144) — согласованная пара к Global (нормализация SettingsMigration: Global⇒Vpn); в production Fallback write-only (чтецов нет — проверено grep), поведение инертно
- `Discord`: Vpn → **Zapret** (~L148)
- `Autostart`: null → **false** (~L150)
- `RestoreConnectionsOnStartup`: true → **false** (~L152)
- `MinimizeToTray`: true → **false** (~L206)
- Уже были дефолтом (не менялись, запинены тестами): MainVpnEnabled=false, TunEnabled=true, Tun=true, YouTube=Zapret.

**Тесты:** `tests/NetCat.Tests/DefaultStateTests.cs` (5 тестов). TDD: RED (3 fail) → GREEN (10/10 с соседними SettingsMigration/PrioritySettings).

---

## 4. Официальный гейт (2337 тестов) — КАСКАД И 4 ПАДЕНИЯ ИСПРАВЛЕНЫ

Базовая линия r10: 2299/2299 green (до моих изменений). После моих изменений:

1. **Каскад Application.Shutdown (61 fail):** мой дефолт MinimizeToTray=false превратил bare `window.Close()` в ~23 тестах в реальный выход приложения (WindowClosing → ExitAsync → Application.Shutdown) → все последующие оконные тесты падали «Идет завершение работы объекта Application». **Фикс только в тестах** (production не тронут): 23 sites `Close()` → `CloseTestWindow()` (штатный тестовый cleanup: exiting=true → WindowClosing early-return → нет Shutdown). 7 мест оставлены как есть после проверки: намеренные тесты close→tray (TrayRecoveryTests, fixture сам ставит MinimizeToTray=true), manual exiting=true (TrayInteraction/TrayRecovery Dispose), plain-Window (SubscriptionAlias, часть TouchpadScroll).
2. **Гейт после каскад-фикса: 4 fail / 2333 pass.** Все 4triaжированы и исправлены:
   - F1 `Candidate9Tests.RouterEnsureRunningIsNoOpWhenFingerprintMatches` (:732): мой дефолт Global сделал «mode toggle» теста no-op → toggle теперь на Rules (интент сохранён: смена fingerprint → рестарт).
   - F2 `TrafficProbeUxTests:118`: stale-пин «HTTP / SOCKS5» (литерал исчез из XAML в Codex-era правке 02:20, не full-gated) → «HTTP-пинг» (стабильный литерал страницы подключения).
   - F3 `ModuleUpdateAvailabilityTests:142`: каст Border → Grid (баннер стал Grid в Codex banner-fix, MainWindow.xaml:75).
   - F4 `ScaleAutomaticallyPersistsWithoutSavingUnrelatedDrafts`: invariant committed≠Store.Load() из-за несогласованной пары Mode=Global+Fallback=Direct (миграция меняла State/committed, файл kept Direct) → фикс F4 (Fallback default Vpn, см. §3).
3. **После фиксов: 9/9 green** (4 фикса + 5 DefaultStateTests).
4. **НОВЫЙ, на Investigation:** в текущем прогоне гейта упал `ReviewFixesTask12Tests.OneObserversRecoveryDoesNotDisturbOtherObserversCounters` (Expected: Healthy, Actual: TransientDegraded, ReviewFixesTask12Tests.cs:41) — не был среди 4 предыдущих; suspected flaky/timing. План: после завершения сборки прогнать изолированно (systematic vs flaky).

---

## 5. В Прогрессе: официальная сборка + деплой в VM11

- **Сборка (запущена, ~20 мин):** `powershell -File scripts/Build-Test.ps1 -BuildName NetCat-DefaultState1` (фоновый shell sh_2918772b1001Ppz2yWicoq1XHr, PID 47288). Выполняет полный гейт (ожидается 2337/2337, см. ReviewFixesTask12 выше) + publish → `artifacts/NetCat-DefaultState1/NetCat.exe` (+ modules/ + manifest). Лог: `.superpowers/sdd/2026-12-20-dnd-polish/build-defaultstate1.log` (UTF8). Prereqs проверены на диске (bin/modules.lock.json, bin/tg-runtime/NetCat.Telegram.exe, bin/tor, bin/geoip/geoip.dat, bin/geosite/geosite.dat).
- **Деплой-скрипт готов:** `.review/deploy-defaultstate1.ps1` (host-side). Последовательность: (1) стоп процессов NetCat/sing-box/xray/tor в VM ПЕРВЫМИ; (2) бэкап+удаление settings.dpapi, desired-state.json(+.bak), ui-state.json с суффиксом `.pre-defaults` в C:\Users\astra\AppData\Local\NetCat; (3) копирование артефакта в C:\NetCat-Test\DefaultState1\ (New-PSSession/Copy-Item -ToSession) + SHA256 host-vs-guest; (4) перепривязка scheduled task `NetCatYadro` (Execute/WorkingDirectory) + Start-ScheduledTask + проверка PID; (5) верификация: diagnostic.log tail (`exe=C:\NetCat-Test\DefaultState1\NetCat.exe`, `desired vpn=off tun=on`), процессы = только NetCat (НЕ sing-box/tor — нет автостарта), TCP microsoft.com:443 + 1.1.1.1:443 = OK (google FAIL = регионалка, ожидаемо).

**Шаги после сборки:** результат гейта → (если ReviewFixesTask12 красный — изолированный прогон, triage flaky vs systematic) → деплой-скрипт → верификация VM → **зрительская приёмка пользователем** (UI: «Весь трафик», переключатели off, YouTube/Discord «Через Zapret», zapret остановлен, nicего не авто-стартовало) → финальное ревью всей ветки (этот документ для него).

---

## 6. Изменённые файлы (сводно)

**Мои (эти сессии):**
- `src/NetCat.Core/Models.cs` — 6 дефолтов (§3)
- `src/NetCat.UI/RuleDragController.cs` — снимок призрака + lift 1.05 (§2)
- `tests/NetCat.Tests/DefaultStateTests.cs` — новый (5 тестов)
- `tests/NetCat.Tests/YadroPresentationTests.cs` — +4 теста (Ghost_ ×3 + symmetry guard)
- `tests/NetCat.Tests/Candidate9Tests.cs`, `TrafficProbeUxTests.cs`, `ModuleUpdateAvailabilityTests.cs` — F1-F3
- 13 тестовых файлов — каскад-фикс CloseTestWindow (Candidate10×3, ApplicationUpdateHandoff, AppearanceAutosave, AppearanceLayout, Candidate32UiAudit×3, ModuleUpdateAvailability×2, ManualRecovery, PriorityRegression, TelegramConnectCrash, TrafficProbeUx×4, TouchpadScroll×4, VpnMonitoring)
- `.review/deploy-defaultstate1.ps1` — новый
- Документы: `docs/superpowers/specs/2026-12-20-{default-state,dnd-polish}-design.md`, `docs/superpowers/plans/2026-12-20-{default-state,dnd-polish}.md`, ledgers `.superpowers/sdd/2026-12-20-{default-state,dnd-polish}/progress.md`, логи `.superpowers/sdd/2026-12-20-dnd-polish/*.log`

**Тор-агент (закрытая сессия):** `src/NetCat.Network/TorService.cs`, `TorConfiguration.cs`; тесты TorAutoBootstrapTests.cs, BuiltinTorFoundationTests.cs, ReviewFixesTask17Tests.cs.

---

## 7. Окружение и ограничения (важно для ревьюера и доработки)

- **Без git-коммитов** (требование пользователя); состояние проверять на диске.
- **Хостовый NetCat PID 13444** (запущен 17.12, elevated) — НЕ трогать/НЕ рестартить.
- **VM11**: гость astra/<VM11_PASSWORD>; доступ `Invoke-Command -VMName VM11 -Credential`; elevated-исполнение = scheduled task `NetCatYadro`; иногда `-EncodedCommand` (антивирус блокирует прямые скрипты); часовой пояс +0300; diagnostic.log читать с `-Encoding UTF8`.
- **PowerShell-уроки**: `-f` вместо хрупкой конкатенации; ASCII-якоря в Select-String (кириллица ломается кодовой страницей консоли); логи писать `Out-File -Encoding utf8` (`>` пишет UTF-16).
- **google.com:443 TCP FAIL из VM** — региональная блокировка, не баг NetCat.
- **DPI-окна Tor**: временные блокировки эндпоинтов — нормальное поведение среды; bounded-retry (5 ретраев) — штатный механизм.
- В VM сейчас=testовый билд агента с патчем RestoreConnectionsOnStartup=true — будет сброшен деплоем (§5).

## 8. Фокус для финального ревью (Review Focus)

1. `ReviewFixesTask12Tests.OneObserversRecoveryDoesNotDisturbOtherObserversCounters` — flaky или systematic? (единственный открытый красный тест).
2. Дефолт `Fallback=Vpn` — write-only подтверждён grep, но ревьюеру стоит независимо проверить отсутствие читателей в рантайм-конфигурации.
3. DnD: снимок строки делается ДО скрытия/сдвигов — проверить порядок и DPI-масштабирование в `RuleDragController.cs` (~L178-192).
4. `RestoreConnectionsOnStartup=false` — осознанное изменение семантики (при старте ничего не reconnect'ится; пользователь включает сам). Убедиться, что нет мест, ожидающих авто-reconcile.
5. Каскад-фикс в тестах: 7 «оставленных как есть» мест действительно безопасны (проверены, но второй взгляд не помешает).
6. Деплой-скрипт `.review/deploy-defaultstate1.ps1`: порядок «стоп процессов → бэкап → удаление» критичен (иначе приложение перезапишет state при выходе).