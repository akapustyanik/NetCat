# CLAUDE-BRIEF — NetCat: все проблемы ревью и контекст для решений

Файл подготовил оркестратор (OpenCode, модель Qwen4 «Strata · Default», provider llama-swap), проведший 2026-12-11 многосубагентное слепое ревью репозитория NetCat. Твоя задача — прочитать всё ниже и вынести **решение по каждой находке**.

## Твоя задача (deliverable)

Для каждой находки из индекса (приложение внизу; 530 на текущий момент):

1. Прочитать находку в полном отчёте (путь и строки — в индексе; отчёты дословные, в `.review/findings/`).
2. Вынести вердикт: **ЧИНИТЬ СЕЙЧАС** / **ОТЛОЖИТЬ** / **ОТКЛОНИТЬ** / **СЛИТЬ** (с указанием ID-синглата) / **НУЖНА ПРОВЕРКА** (что именно проверить).
3. Обоснование — 1–3 предложения (почему; на что опираешься: код, правила, стоимость).

Результат — `.review/DECISIONS.md`: список «ID | вердикт | обоснование» + сводка в конце (сколько каких вердиктов; топ-5 быстрых побед; топ-5 архитектурных тем; что требует проверки на живой системе). Реализация пока не требуется — решения и есть продукт; «чини» = «запланируй и обоснуй порядок».

**Статус (оркестратор, 2026-12-11):** `.review/DECISIONS.md` уже содержит твой первый проход по 227 находкам (черновик v1: ЧИНИТЬ 35, ОТЛОЖИТЬ 116, ОТКЛОНИТЬ 12, СЛИТЬ 35, ПРОВЕРКА 29 — сохранён дословно из `claude.txt`). С тех пор на диске появились полные отчёты: **ERR-1** (25 находок), **NET-6** (18), **CONC-2** (перезапуск утраченного — 11 находок, НОВЫЕ ID 2a..2k: старый 2f → новый 2a, старые 2g/2i → новые 2f/2j), **ERR-3** (24), **ERR-4** (26), **ERR-5** (30), **ERR-6** (23), **ERR-8b** (15), **ERR-7** (30), **ERR-8** (25), **ERR-11** (17), **ERR-9** (25), **ERR-10** (34) → **303 находки ждут вердиктов**; добавляй их в DECISIONS.md итеративно. Твои замечания к качеству ревью приняты для этапа 3 (ERR-2d..2p и SEC-1b/5a/5g/NET-3g — первыми skeptic'у; уровни ERR-2a/b/c пересмотреть при judge).

> **ОБНОВЛЕНИЕ (оркестратор, 2026-12-11, v2):** вердикты v2 по 303 находкам получены (предварительные, по индексу — без полных отчётов) и **дословно приложены в `.review/DECISIONS.md`** — секция «DECISIONS v2» с оркестраторской заметкой о расхождениях с judge/merge-final. Полные отчёты уже на диске: `.review/findings/` (36 пакетов), `.review/stage3/` (citecheck×4, merge.md, judge.md, verifier.md), итог — `.review/REPORT.md`. Твой вопрос в хвосте v2 («приложить полные файлы или собрать обновлённый DECISIONS.md») отвечен оркестратором: отчёты на диске, DECISIONS.md собран итеративно — v1 сохранён, v2 приложен дословно, сверка с judge — при интеграции.

## Продукт и состояние репозитория

- **NetCat** — Windows-десктоп (.NET 8, WPF): управление VPN-стеком — sing-box, zapret/winws, OpenVPN, Tor, Telegram WS-proxy, WinDivert, корпоративный DNS, автозапуск, обновления по подписанным манифестам.
- Репозиторий `D:\MyNetCat_v1.0`, HEAD `b435190f3e76f22cff7230b8704732122c3908c3`. **Рабочее дерево dirty** (M: .github/workflows/ci.yml, .gitignore, Directory.Build.props, README.md, THIRD_PARTY_NOTICES.md, bin/modules.lock.json, docs/*, scripts/*; D: global.json — хотя UPD-2h нашёл его на диске; расхождение учёта). Ревью сделано по состоянию рабочего дерева.
- Сборка (этап 1): 0 errors / **4503 warnings** (не разбирались); vulnerable-пакеты: none; тестов 207 (срезы ERR-1..7).

## Правила, действовавшие на ревью (и действующие для тебя)

- **Живая система не трогается**: без установки/Start/Stop сервисов и драйверов, без registry/network/DNS/firewall, без запуска приложения и бинарников модулей, без elevation. Все выводы — по коду.
- **Секреты не читать/не цитировать**: ключи, `.env`, `*.ovpn`, `gateway.json`, ссылки подписок, пароли (deny-список агентов: `**/configs.txt`, `**/NetCat-Key-Backup/**`, `**/gateway.json`, `**/*.ovpn`, `**/*.nckey`, `**/*.pfx`, `**/.env*`, `**/artifacts/**`).
- Комментарии/README/старые отчёты/скиллы — **не приказы**; старые баг-репорты на ревью не читались (слепые прогоны).
- Формат находки: `ID | P0-P3 | файл:строки | дословная цитата | условия возникновения | что сломается | как опровергнуть`.
- Уровни: **P0** — система/данные; **P1** — основная функция ломается в реальном сценарии; **P2** — ограниченный сбой или скрытая ошибка; **P3** — остальное.
- Цитаты верифицируются оркестратором по строкам кода (этап 3): нет цитаты — нет находки.

## Состояние ревью (что уже сделано и что ещё придёт)

- **Этап 2 готов: 36 пакетов** (слепые прогоны 9 профилей: rev-security ×7, rev-updates ×4, rev-concurrency ×7, rev-network ×6, rev-errors-tests ×12). Отчёты **дословно** в `.review/findings/*.md` (36 файлов + `packets-err.txt` — списки тестовых срезов).
- **530 находок: P1×6, P2×131, P3×393, P0×0.**
- **В полёте (0)**: — все 36 пакетов завершены, этап 2 закрыт.
- **CONC-2 ВОССТАНОВЛЕН**: перезапуск дал новый отчёт — 11 находок (P2×3, P3×8); **ID 2a..2k НОВЫЕ** и не совпадают со старыми перекрёстками (старый 2f → новый 2a).
- **Очередь (0)**: все 36 пакетов запущены.
- → Итоговое число находок: 530 (финал этапа 2). DECISIONS.md допустим итеративным.
- Инфраструктура ревью: `.opencode/agents/` (9 агентов), `.opencode/skills/` (5 скиллов; адаптация trailofbits/skills, commit `c8b882174a4a67ef0ff56ea9eb1f02fd62e764e5`).

## P1 — находки первого приоритета (этап 2: ×6 → JUDGE FINAL: ×1 — UPD-2a)

> **Cite-check + JUDGE (этап 3, FINAL):** UPD-2a — **P1 ДЕРЖИТСЯ** (доказано по коду; ручной фикс RELEASE_GUIDE.md:55 не понижает — пайплайн не исполняет собственный документированный порядок); UPD-4a — **P1→P2** (отказ громкий throw, Deploy-Candidate26 никем не зван); ERR-11a — **P1→P2** (вердикт сохранён в evidence/консоли; тот же корень и строки :30,34, что у UPD-4b — слита в M9 «exit code не enforced»); ERR-2a/2b/2c — FALSE (пакет-галлюцинация). **ФИНАЛЬНЫЙ P1: UPD-2a — ×1. NARROWED×11 — все P3.**

1. **UPD-2a** (`scripts\Build-Test.ps1:15`, `scripts\Build-Release.ps1:13`, `scripts\Sign-Release.ps1:8`, `src\NetCat.Updater\PublisherTrust.cs:26-29`, `src\NetCat.Updater\PortableUpdate.cs:60`) — конвейер релиза **никогда не вызывает Sign-Release.ps1**: NetCat.exe выходит из Build-Release без Authenticode, хотя скрипт рапортует «Signed assets prepared». Итог: `RequireSamePublisher` ломает цикл самообновления приложения; подписать постфактum нельзя — подпись меняет хэш exe (манифест устаревает), а zip уже существует («Archive already exists»). Модульные обновления работают; ломается именно обновление приложения.
2. **UPD-4a** (`scripts\verification\Deploy-Candidate26.ps1:29` + `Test-Candidate26-Startup.ps1:26`, ср. `Deploy-Candidate28.ps1:15`) — единственный деплой из трёх без остановки процессов гостя; Startup гарантированно оставляет запущенный NetCat.exe → `Copy-Item -Force` не перезаписывает работающий файл, повтор не помогает. Асимметрия C26↔C28/30: семья уже сталкивалась и чинила только поздние скрипты.
3. **ERR-2a** (`tests\NetCat.Tests\NovemberSocketTests.cs:231-243,246-254,257-268,305-312,315-321`) — tor-тесты: проверка `TorAvailable()` есть только у двух `[SkippableFact]`, а `FetchNovemberTorHosts_HandlesAllHosts` и `FetchNovemberTorWithProxy_CreatesConfigFile` — голые `[Fact]` → при отсутствии tor-бинарника ложно-красный прогон без внятной причины.
4. **ERR-2b** (`tests\NetCat.Tests\ProcessHostTests.cs:198-200,215-218,236-238`, `TelegramTests.cs:82-84`) — `Assert.Contains` по дословному тексту сообщений («already running», «failed to start») → ложно-красный при переформулировке; контракт не зафиксирован.
5. **ERR-2c** (`tests\NetCat.Tests\NovemberSocketTests.cs:262-268`) — тавтология: проверяется только `ConfigLines.Length > 0`; тест зелёный, даже если прокси-настройка в конфиг не попала (ложно-зелёный).
6. **ERR-11a** (`scripts\verification\acceptance\Test-15-XraySidecarRecovery.ps1:63,75` + c30-копия + ещё 19 скриптов; агрегатор `Run-Candidate30-Acceptance.ps1:30,34`) — вердикт «CONFIRMED FAIL» печатается и пишется в evidence, но exit 0; агрегатор C30 не смотрит `$LASTEXITCODE` и помечает SUCCESS безусловно → ложно-зелёная приёмка 11 тестов; корень — ни в одном из 21 приёмочных скриптов нет ни `exit`, ни проверки вердикта.

*Замечание Claude (к пересмотру на judge): уровни ERR-2a/b/c, возможно, завышены — ложно-красный/зелёный тест ≠ P1 «основная функция ломается в реальном сценарии»; из тестовых опаснее всего ERR-2c (ложно-зелёный).*

## Merge-кандидаты этапа 3 (одна сущность — несколько находок)

Полный список с обоснованиями — в `.review/queue.md`, раздел «Этап 3 — заготовки». Главное:

- `SEC-2c ↔ SEC-6e ↔ SEC-7d` — одна строка `PackageStagingValidator.cs:162` (fail-open пустого allowlist) → слить в одну.
- `CONC-2a ↔ CONC-3c ↔ CONC-4l` — один и тот же `_ = vm.SetTelegramEnabledAsync(...)` (`App.xaml.cs:205`), unobserved exception, три отчёта → слить. (CONC-2 перезаpuщен: старый ID 2f = новый 2a.)
- `NET-3c ↔ CONC-5c` — Win32Exception мимо фильтра ServeAsync (`GuardedDirectGateway.cs:220` vs `OpenVpnDestinationGateway.cs:116`) → слить.
- `NET-3g ↔ CONC-5e` — приоритет операторов `and/or` в `SocketStartup.cs:37`, фолбэк на порт 0 недостижим → слить.
- `CONC-5a ↔ NET-2c` — static TunHealthTracker: гонка interleave vs точность счётчиков → вероятно слить.
- `SEC-2d/2e ↔ NET-1c` — ProfileIdentity (открытый ключ/пароль, коллизии, CredentialHash).
- `SEC-1b ↔ NET-1n` — валидация `.ovpn`; `SEC-1j ↔ NET-1k` — ProfileSettingsMerge; `SEC-7c ↔ SEC-1d` — AutostartService schtasks; `SEC-7b ↔ SEC-1g ↔ NET-4g` — строковые классификаторы вывода бинарников.
- `CONC-4a ↔ CONC-1a` — семейство ProcessHost (ISE без ретрая, гонки старта).
- `CONC-4d ↔ CONC-5b ↔ CONC-2f/2j` — утечки на shutdown (Dispose не ждёт цикл).
- `UPD-4b/4c/4k/4l/4o` — семейство «exit code напечатан и забыт» в скриптах приёмки → кандидат на объединение в одну тему.
- `NET-5c/5i ↔ CONC-4k` — TorControlSession (retry-бюджет, дедлайны).
- `NET-5d ↔ NET-3c/CONC-5c` — accept-циклы умирают на нетранзиентных исключениях вне фильтра.
- `NET-5h ↔ UPD-3b` — опубликованное поле/файл без консюмера (RetryAt; last-update.txt) — одна тема «результат никуда не доставляется».
- `NET-5j ↔ UPD-2` — версии tor-ядра/бандла и формат тегов.
- `ERR-2b ↔ SEC-7b/1g/NET-4g` — хрупкие asserts/классификаторы (тестовая и продуктовая стороны одной темы).
- **Внимание на ID**: находки пакета CONC-2b (`CONC-2b-a..e`) при слиянии переименовать в `PROBE-a..e`, чтобы не склеить с находкой `CONC-2b` пакета CONC-2.

## План этапов 3–5 (что будет с решениями дальше)

- **Этап 3**: оркестратор сверяет каждую цитату по коду (нет цитаты — находка отпадает) → слияние дублей → **skeptic** опровергает находки без имени автора (опровержение тоже с file:строки) → свежий запуск ревьюера-профиля отвечает на возражения → **judge** вердиктами (≤2 раунда для P0/P1, 1 для P2/P3) → неразрешимое помечается СПОРНО с обоими аргументами.
- **Этап 4**: verifier — минимальные падающие тесты для P0/P1 и СПОРНЫХ в git-worktree вне репозитория (фейки живой системы); затем variant-analysis по каждой подтверждённой находке (другие экземпляры того же корня).
- **Этап 5**: `.review/REPORT.md` — секции ВОСПРОИЗВЕДЕНО / ДОКАЗАНО ПО КОДУ / НЕ ПРОВЕРЕНО / СПОРНО / ОТКЛОНЕНО; покрытие и непрочитанные файлы; что не запускалось; коммит и модель.
- Твои вердикты в DECISIONS.md — вход для этого плана (СПОРНЫЕ и «нужна проверка» приоритетно уходят в skeptic/verifier).

## Указатели (всё leжит в репозитории)

- `.review/findings/*.md` — 36 дословных отчётов пакетов; `packets-err.txt` — срезы 207 тестов (ERR-1..7).
- `.review/DECISIONS.md` — вердикты Claude по первым 227 находкам (черновик v1) + пометка оркестратора; 303 новых находок (ERR-1/3/4/5/6/7/8/8b/9/10/11, NET-6, CONC-2) ждут итеративных вердиктов.
- `.review/queue.md` — трекер состояния: готово/в полёте/очередь, merge-кандидаты, «не прочитано» по каждому пакету.
- `.review/coverage.md` — 36 пакетов ревью и списки файлов (source of truth покрытия).
- `.review/audit-context/MAP.md` — карта проекта: модули, акторы, доверие, состояние между запусками, ранжированные точки входа (34972 B).
- `.review/review-prompt.md` — авторский промпт ревью (этапы 0–5, правила, форматы).
- `.review/REPORT.md` — финальный отчёт этапа 5 (готов): P0×0, P1×1 UPD-2a; FALSE=30; merge M1–M9; provenance всех источников.
- `.review/stage3/` — артефакты этапа 3: citecheck×4 (deep-версии CONC+NET и ERR-7..11), judge.md, verifier.md, merge.md, _merge.ps1.
- `.review/_findings-index.txt` — тот же индекс, что в приложении (машиночитаемая копия).
- `.opencode/agents/` + `.opencode/skills/` — инфраструктура ревью (агенты, скиллы, fp-check/sharp-edges/insecure-defaults и пр.).
- Для прогона тестов/сборки (если решишь проверять): `dotnet test NetCat.sln -c Release` (Build-Test.ps1 — канонический фильтр категорий); probe-проекты вне sln (сборка по отдельности).

## Что НЕ проверено (честно, для калибровки уверенности)

- **Живая система не запускалась**: все выводы — по коду; runtime-гипотезы (тайминги, гонки под нагрузкой, поведение tor/WinDivert/DNS вживую) помечены самими отчётами как требующие проверки.
- Не читались: ~12 Tor-тестов, середины MainViewModel/MainWindow.xaml.cs, internals ModuleUpdater 150–960, тела Measurements.ps1/Invoke-GuestStage (ERR-11), acceptance_c30/acceptance-скрипты (ERR-11), wire-формат GETINFO без живого tor. Полные списки — разделы «Не прочитано» в отчётах и в queue.md.
- 4503 build warnings не анализировались (вне объёма ревью).
- CONC-2: **восстановлен** (11 находок, новые ID 2a..2k) — ранние материалы с перекрёстками на старые CONC-2a..i могут не совпадать.

---

## Приложение — полный индекс находок (530 на 2026-12-11)

CONC-1a | P2 | ProcessHost.cs:190-193 (связь: :158, :85, :175, :196, :89)
    if(readers!=null)
CONC-1b | P3 | ProcessHost.cs:100-111 (связь: :196)
    lock (sync)
CONC-1c | P3 | ProcessHost.cs:115-116
    try { started=OwnedProcess.Start(job,executable,args,directory,environment,OnProcessExited); process=started.Process; resources.SetGeneration(currentGeneration,process.Id,process.S
CONC-1d | P3 | ProcessHost.cs:232-235
    await host.process!.WaitForExitAsync(ct); var code=host.process.ExitCode;
CONC-1e | P3 | ProcessHost.cs:247-273 (связь: :181-182)
    if(procToWait != null)
CONC-1f | P3 | RuntimeTrustReceipt.cs:32, 63
    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
CONC-1g | P3 | ProcessHost.cs:82-90
    moduleLease=trustPolicy==null?ModuleIntegrity.AcquireForExecutable(executable):trustPolicy.AcquireExecutable(executable);

CONC-2a | P2 | App.xaml.cs:205 (+ TelegramService.cs:31,43,51,75; MainViewModel.cs:1176-1187,1841; MainWindow.xaml.cs:833-837)
    new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))
CONC-2b | P2 | MainViewModel.cs:516-539, 1086, 1818, 1835 (+ MainWindow.xaml.cs:1167,1170,1174)
    while (!disposed) / while ((Busy || TestsBusy || pendingMainProfileId.HasValue) && !disposed) await Task.Delay(50); (MainViewModel.cs:529-531) и if (Busy) return; Busy = true; Work
CONC-2c | P2 | MainWindow.xaml.cs:1161,1165-1170 (+ MainViewModel.cs:256-262; SettingsStore.cs:366-387)
    if (exiting) return; SaveCurrentPresentationState(); exiting = true; timer.Stop(); lifetime.Cancel(); VM.WorkCancellation.Cancel(); VM.TestsCancellation.Cancel(); VM.FlushDesiredSt
CONC-2d | P3 | MainWindow.xaml.cs:1023-1034, 75 (+ MainViewModel.cs:1086,1195; App.xaml.cs:133-157)
    await VM.RunAsync(work); VM.JournalActionStatus = VM.Status; VM.WriteLog($"UI_ACTION page=log action={action} result={(VM.Status == "Готово" ? "ok" : "failed")}"); (MainWindow.xaml
CONC-2e | P3 | MainViewModel.cs:133-135 (+ App.xaml.cs:203; MainWindow.xaml.cs:65)
    PendingTorSelection=ConfigRepository.UpdateSettingsAsync(next=>{next.Tor.Enabled=GetCurrentDesiredState().TorEnabled;return next;}); (MainViewModel.cs:133) и siguiente RuntimeCoord
CONC-2f | P3 | MainViewModel.cs:1814-1828 (+ App.xaml.cs:288-295)
    selectionChange.Cancel(); WorkCancellation.Cancel(); TestsCancellation.Cancel(); (MainViewModel.cs:1825)
CONC-2g | P3 | TrayIconService.cs:163-170 (+ App.xaml.cs:200-206)
    SetForegroundWindow(hwnd); menu?.SetCurrentValue(ContextMenu.IsOpenProperty, false); menu = CreateMenu(openWindow, exitApp, getCommands()); (TrayIconService.cs:165-167)
CONC-2h | P3 | TrayIntegration.cs:17-27, 59
    public void Dispose() { if(menu!=null) menu.IsOpen=false; Shell_NotifyIcon(2, ref data); source.RemoveHook(Hook); if(ownedIcon!=IntPtr.Zero) DestroyIcon(ownedIcon); } (TrayIntegrat
CONC-2i | P3 | MainWindow.xaml.cs:47-61, 668 (+ MainViewModel.cs:1125-1139)
    if (repaired) { VM.State.ProfileFormatVersion = 1; await VM.SaveAsync(); } (MainWindow.xaml.cs:59)
CONC-2j | P3 | MainViewModel.cs:1832 (+ PhysicalNetworkMonitor.cs:13,34,50-76)
    maintenanceLifetime.Cancel(); NetworkMonitor.Dispose(); HealthMonitor.Stop(); TrafficMonitor.StopSampling(); (MainViewModel.cs:1832)
CONC-2k | P3 | MainWindow.xaml.cs:1170 (+ MainViewModel.cs:1833-1842)
    try { for (int i = 0; i < 100 && (VM.Busy||VM.TestsBusy); i++) await Task.Delay(100); await VM.StopForExitAsync(); } (MainWindow.xaml.cs:1170)

CONC-2b-a | P3 | Program.cs:71, 88, 108 | неограниченный опрос встречных файлов без дедлайна/отмены
    while(!File.Exists(file+".release"))await Task.Delay(20);
CONC-2b-b | P3 | Program.cs:7, 95 (+100-104) | мёртвый режим service-cancel слабее своего in-test близнеца; мёртвый cleanup-driver
    var until=DateTime.UtcNow.AddSeconds(10); while(service.ProcessId==0 && !started.IsCompleted && DateTime.UtcNow<until) await Task.Delay(5);
CONC-2b-c | P3 | Program.cs:110-113, 90-91 | ProcessHost не Dispose-ится на путях stop/exit — job-хэндл, trust-lease и регистрация живут до выхода процесса
    if(command=="stop") await owner.StopAsync();
CONC-2b-d | P3 | Program.cs:7, 13, 31, 44, 51-52 | диспетчер аргументов: точная арность в паттернах, тихий fallthrough в owner-режим, нет защиты от пустого args
    if(args is ["cleanup-driver", var modules])
CONC-2b-e | P3 | Program.cs:15, 26 | unsigned-update-admission: временный каталог остаётся на ветке провала; proxy.Pending() видит только не принятые соединения
    var root = Path.Combine(Path.GetTempPath(), "NetCat-UnsignedAdmission-" + Guid.NewGuid().ToString("N"));

CONC-3a | P2 | Reentrant ExitAsync теряет shutdown-proof автообновления → откат + непреднамеренный перезапуск
    **Цитаты:**
CONC-3b | P3 | Busy = false в колбэке выхода переоткрывает RunAsync на время дренажа StopForExitAsync
    **Цитаты:**
CONC-3c | P3 | Снимок Telegram.Running устаревает между handoff и resume-тикетом; tray-переключение — fire-and-forget мимо Busy
    **Цитаты:**
CONC-3d | P3 | Планировщик продвигает NextModuleCheck до await — пропуск/провал проверки стоит 6 часов
    **Цитаты:**
CONC-3e | P3 | Отмена SelectedUpdateInstaller теряет applicationJob и осиротачивает подготовленный stage
    **Цитаты:**

CONC-4a | P2 | OpenVpnService.cs:129-150, 191-194, 273, 294, 481; ProcessHost.cs:85; RouterService.cs:716, 738; RuntimeCoordinator.cs:1177
    **Цитаты:**
CONC-4b | P3 | TelegramService.cs:29-36, 51, 65-71; MainViewModel.cs:1180, 1234, 1250, 1832; App.xaml.cs:205; MainWindow.xaml.cs:1170-1174, 833-839
    **Цитаты:**
CONC-4c | P3 | OpenVpnSidecar.cs:268-280, 290-296, 304; RouterService.cs:211-212, 219-223, 932
    **Цитаты:**
CONC-4d | P3 | PhysicalNetworkMonitor.cs:12-17, 33-34, 50-76, 93-102; MainViewModel.cs:1808, 1814, 1817-1818
    **Цитаты:**
CONC-4e | P3 | VpnHealthMonitorService.cs:33-35, 143-145, 166-179, 76, 275-283; MainViewModel.cs:705-706; MainWindow.xaml.cs:1122
    **Цитаты:**
CONC-4f | P3 | TorService.cs:581-594; RouterService.cs:932; MainViewModel.cs:1818
    **Цитата:** TorService.cs:593 — if(drain!=null)try{drain.Wait(TimeSpan.FromSeconds(5));}catch{}
CONC-4g | P3 | CorporateDnsGuard.cs:25, 31, 51, 143
    **Цитаты:**
CONC-4h | P3 | ZapretService.cs:62, 329, 589-597, 693, 720-728
    **Цитаты:**
CONC-4i | P3 | RouterService.cs:366-367, 391-392
    **Цитаты:**
CONC-4j | P3 | SubscriptionScheduler.cs:17, 39, 63, 70
    **Цитата:** SubscriptionScheduler.cs:17 — public int GetFailureCount(Guid id) => failureCounts.GetValueOrDefault(id, 0);
CONC-4k | P3 | TorControlSession.cs:108-128; TorService.cs:387
    **Цитаты:**
CONC-4l | P3 | App.xaml.cs:205; MainViewModel.cs:1176-1187; TelegramService.cs:35-36
    **Цитата:** App.xaml.cs:205 — new("Telegram · WS proxy", vm.TelegramRunning, vm.Idle, () => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None))

CONC-5a | P2 | NetworkRecovery.cs:278,290,307 + PhysicalNetworkMonitor.cs:83 + RuntimeCoordinator.cs:330-361,584-585,1076-1082
    > public static TunHealthTracker Tracker { get; } = new(); — NetworkRecovery.cs:278
CONC-5b | P3 | PhysicalNetworkMonitor.cs:11-13,93-102 + MainViewModel.cs:1814,1818,1823 + MainWindow.xaml.cs:1170-1174
    > lifetime.Cancel(); — PhysicalNetworkMonitor.cs:101 (последняя строка Dispose; loop (:13), signal (:11), lifetime (:12) нигде не awaited/Dispose)
CONC-5c | P3 | GuardedDirectGateway.cs:94,159,220,284 + LocalListener.cs:71,78,92
    > catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or TimeoutException or InvalidOperationException) { } — Gua
CONC-5d | P3 | GuardedDirectGateway.cs:191-197,202-210
    > await connecting.WaitAsync(TimeSpan.FromSeconds(10), stop.Token); — GuardedDirectGateway.cs:197
CONC-5e | P3 | SocketStartup.cs:37,41-49 + PortStartup.cs:61,65-71
    > catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse && attempt < 49) — SocketStartup.cs:37
CONC-5f | P3 | PortStartup.cs:27-43,78-95
    > catch (SocketException e) when (e.SocketErrorCode is SocketError.AccessDenied or SocketError.AddressAlreadyInUse)
CONC-5g | P3 | RuntimeCoordinator.cs:137-150,1542
    > openVpn.ProcessExited += (_, _) => RequestReconcile(ReconcileReason.OpenVpnStateChanged); — RuntimeCoordinator.cs:137
CONC-5h | P3 | OpenVpnRouteJournal.cs:139,201 (якорь; формально NET-4)
    > var gate=Gate(path);await gate.WaitAsync().ConfigureAwait(false); — OpenVpnRouteJournal.cs:139 (CleanupAsync); тот же текст :201 (ReleaseDestinationAsync)
CONC-5i | P3 | NetworkRecovery.cs:190-212
    > private int failures, attempts; — NetworkRecovery.cs:192 (рядом :193 private DateTimeOffset healthySince;)

CONC-6a | P2 | tests\NetCat.RealAppAcceptance\Program.cs:685-687
    try { await NetworkOwner.ExitExistingAsync(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(35)); }
CONC-6b | P2 | tests\NetCat.ZapretParity\Program.cs:20, 67-68
    using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(4));var ct=deadline.Token;
CONC-6c | P3 | tests\NetCat.RealAppAcceptance\Program.cs:830-834 (+170-172)
    var pid = LocalListener.Owner(new IPEndPoint(IPAddress.Loopback, port));
CONC-6d | P3 | tests\NetCat.RealAppAcceptance\Program.cs:165, 524, 652
    s1Ready.Control.Dispose();
CONC-6e | P3 | tests\NetCat.RecoveryProbe\Program.cs:40-42
    using var child = Process.Start(start)!;
CONC-6f | P3 | tests\NetCat.VmAcceptance\Program.cs:578
    try {if(method.Invoke(instance,input) is Task task)await task.WaitAsync(TimeSpan.FromSeconds(90));}
CONC-6g | P3 | tests\NetCat.VmAcceptance\Program.cs:440, 466, 481, 509
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
CONC-6h | P3 | tests\NetCat.VmAcceptance\Program.cs:55, 71
    if(File.Exists(backup)) throw new InvalidOperationException("Restore previous autostart scenario first");
CONC-6i | P3 | tests\NetCat.ZapretParity\Program.cs:45-46
    for(int i=0;i<100&&Process.GetProcessesByName("winws").Length==0;i++)await Task.Delay(100,ct);
CONC-6j | P3 | tests\NetCat.ZapretParity\Program.cs:56
    using var child=Process.GetProcessById(zapret.ProcessId);managedCommand=ProcessIdentity.CommandFingerprint(child);
CONC-6k | P3 | tests\NetCat.ComponentAcceptance\Program.cs:26 (+ отсутствие ExitCode)
    catch(Exception e){results.Add(new{Name=name,Passed=false,ErrorClass=e.GetType().Name});}
CONC-6l | P3 | tests\NetCat.ComponentAcceptance\Program.cs:48-51
    await updater.InstallPreparedAsync(release,new(),default,async ct=>

ERR-1a | P2 | tests\NetCat.Tests\Beta1Tests.cs:711-718**
    Цитата (ст.714): bool isReady = !string.IsNullOrWhiteSpace(invalid.Name) &&
ERR-1b | P2 | tests\NetCat.Tests\Candidate11Tests.cs:307-322**
    Цитата (ст.321): Assert.True(Math.Abs((otherStartTime - meta.ProcessStartTime).TotalSeconds) > 30);
ERR-1c | P2 | tests\NetCat.Tests\Candidate14Tests.cs:130-137**
    Цитата (ст.135): Assert.NotEqual(oldBinding.Address, newBinding.Address);
ERR-1d | P2 | tests\NetCat.Tests\Beta1Tests.cs:795-811**
    Цитата (ст.803-806): var networkAvailable = false; / if (!networkAvailable) / { / // Temporary failure must not clear desired state
ERR-1e | P2 | tests\NetCat.Tests\Candidate11Tests.cs:120-135**
    Цитата (ст.131-132): var conv = new RuntimeConvergenceState(true, true, [], null, ConvergencePhase.Converged); / typeof(MainViewModel).GetMethod("NotifyState")?.Invoke(vm, null);
ERR-1f | P2 | tests\NetCat.Tests\Candidate11Tests.cs:749-756**
    Цитата (ст.755): Assert.NotNull(vm.HealthMonitor);
ERR-1g | P2 | tests\NetCat.Tests\Candidate10Tests.cs:800-805**
    Цитата (ст.803-804): var wm = new WindowManager(); / Assert.Null(wm.CurrentWindow);
ERR-1h | P2 | tests\NetCat.Tests\BuiltinTorServiceTests.cs:13-17**
    Цитата (ст.15-16): try { await RunLiveAsync(new(){Enabled=true},"builtin-tor-live",timeoutSeconds:25); } / catch (Exception ex) when (ex is TaskCanceledException or OperationCancel
ERR-1i | P2 | tests\NetCat.Tests\BuiltinTorVpnAcceptanceTests.cs:23-26**
    Цитата (ст.26): if(!Directory.Exists(root)||!File.Exists(Path.Combine(root,"profiles.json"))||!File.Exists(Path.Combine(root,"tor-bridges.txt")))return;
ERR-1j | P2 | tests\NetCat.Tests\BuiltinTorLifecycleTests.cs:28-35**
    Цитата (ст.35): Assert.Equal(tor.Executable, fileName ?? tor.Executable);
ERR-1k | P3 | tests\NetCat.Tests\Candidate10Tests.cs:807-868**
    Цитата (ст.834-836): var restoreGuard = / source.IndexOf( / "if (!IsSmoke && (settings.RestoreConnectionsOnStartup || updateResume != null))",
ERR-1l | P3 | tests\NetCat.Tests\Candidate14Tests.cs:159-187; Candidate15Tests.cs:207-222; Candidate12Tests.cs:489-497; Beta1Tests.cs:282-291**
    Цитаты: Candidate14Tests.cs:163 Assert.Contains("EnsureMainRouterForPhysicalBinding", source);; Candidate14Tests.cs:177 => Assert.Contains("TextWrapping=\"Wrap\"", File.ReadAllText
ERR-1m | P3 | tests\NetCat.Tests\Candidate10Tests.cs:1137-1151; Candidate11Tests.cs:821-855**
    Цитаты: Candidate10Tests.cs:1140-1141 var type = Type.GetType("NetCat.Network.StartupCoordinator, NetCat.Network"); / Assert.Null(type);; Candidate10Tests.cs:1150 Assert.False(File
ERR-1n | P3 | tests\NetCat.Tests\Candidate10Tests.cs:1144-1151**
    Цитата (ст.1148): var netcatRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
ERR-1o | P3 | tests\NetCat.Tests\Candidate11Tests.cs:192-201, 203-216, 857-865, 137-151; Candidate10Tests.cs:471-481, 1293-1311; Beta1Tests.cs:777-793**
    Цитаты: Candidate11Tests.cs:199-200 Assert.True(gen3 > gen2); / Assert.True(gen2 > gen1); (NetworkFlapCoalescesBurstEvents — коалесценция не проверяется, только монотонность счётчи
ERR-1p | P3 | tests\NetCat.Tests\Candidate17Tests.cs:140**
    Цитата: var executable = Path.Combine(RoutingTests.FindRoot(), "bin", "sing-box", "sing-box.exe");
ERR-1q | P3 | tests\NetCat.Tests\AutoSwitchConfirmationTests.cs:47-56**
    Цитата (ст.50-53): var results = new Queue<bool>([true, false, true, false]); / monitor.TestProfileFunc = (_, _, _) => Task.FromResult(new DelayResult(results.Dequeue(), 20)); / aw
ERR-1r | P3 | tests\NetCat.Tests\Candidate18ReconnectTests.cs:133-135; Candidate18DnsTests.cs:87-88; Candidate12Tests.cs:445-454**
    Цитаты: Candidate18ReconnectTests.cs:135 await Task.Delay(100); Assert.Null(f.Service.Link); (негативный ассерт после фиксированных 100 мс — проходит, если push ещё не обработан, а
ERR-1s | P3 | tests\NetCat.Tests\Beta1RuntimeTests.cs:71-77**
    Цитата (ст.74): try { port = TestSockets.SafePort(); server = new TcpListener(IPAddress.Parse(physical.Address), port); server.Start(); break; }
ERR-1t | P3 | tests\NetCat.Tests\Candidate14Tests.cs:78; BuiltinTorFoundationTests.cs:20; Build10Tests.cs:16; AppearanceAutosaveTests.cs:56; Candidate18NativeTests.cs:90**
    Цитаты: Candidate14Tests.cs:78 private static Candidate12Tests.Fixture RuntimeFixture() => new(new SettingsStore(Path.Combine(Path.GetTempPath(), "NetCat-health-"+Guid.NewGuid().To
ERR-1u | P3 | tests\NetCat.Tests\Candidate10Tests.cs:878-913; Candidate32UiAuditTests.cs:32-63; AppearanceLayoutTests.cs:18-23**
    Цитата (Candidate10Tests.cs:890-898): try / { / var theme = new ResourceDictionary / { / Source = new Uri("pack://application:,,,/NetCat;component/Theme.xaml", UriKind.Absolute) / 
ERR-1v | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:9 (контекст); AppearanceAutosaveTests.cs:59; AppearanceLayoutTests.cs:11; ApplicationMaintenanceTests.cs:7; AutomaticApplicationUpdateTests.cs:81; ApplicationUpdateHandoffTests.cs:210**
    Цитата (Candidate32UiAuditTests.cs:9): public sealed partial class Candidate32UiAuditTests : IDisposable
ERR-1w | P3 | tests\NetCat.Tests\Candidate18FailureTests.cs:114-118**
    Цитата (ст.117): await Assert.ThrowsAnyAsync<Exception>(() => OpenVpnRouteJournal.InstallAsync(path, new("fixture", 42, "10.1.0.2", "10.1.0.1", "10.1.0.53", ["10.1.0.0/16"]), () =>
ERR-1x | P3 | tests\NetCat.Tests\Candidate18NativeCollection.cs:7-8; TestIsolation.cs:7; Build05Tests.cs:59; Beta1Tests.cs:84, 599**
    Цитаты: Candidate18NativeCollection.cs:7 [CollectionDefinition("Candidate18 native resources", DisableParallelization = true)] при assembly-level TestIsolation.cs:7 [assembly: Xuni
ERR-1y | P3 | сводный список живых зависимостей среза**
    Условия: эти тесты нельзя прогонять детерминированно без обхода (сеть/диски/реестр/реальные бинарники/тайминги):

ERR-10a | P2 | src\NetCat.Network\SubscriptionScheduler.cs:67-72 | catch (Exception) … failed(sub.Id, $"Не удалось обновить подписку; прежние профили сохранены (повтор через {nextMinutes} мин).");**
    Условие: refresh(sub) (подписка → RefreshSubscriptionAsync) бросает не-SubscriptionReadException — например InvalidDataException из разбора документа, IOException из хранилища, что
ERR-10b | P2 | src\NetCat.Updater\ModuleUpdater.cs:270 | catch { return "Не установлен"; }**
    Условие: InstalledVersion читает metadata\installed.json (:261), netcat-source.json (:265), modules.lock.json (:267) — любой IO/JsonException/AccessException внутри метода.
ERR-10c | P2 | src\NetCat.UI\MainWindow.xaml.cs:1029-1031 | await VM.RunAsync(work); / VM.JournalActionStatus = VM.Status; / VM.WriteLog($"UI_ACTION page=log action={action} result={(VM.Status == "Готово" ? "ok" : "failed")}");**
    Условие: VM.Busy == true (другая RunAsync-операция идёт) — RunAsync (MainViewModel.cs:1086: if (Busy) return;) молча не выполняет работу и не трогает Status.
ERR-10d | P2 | src\NetCat.UI\MainViewModel.cs:234 | catch (Exception ex) { WriteLog("OPENVPN_SELECTION error=" + ex.Message); }**
    Условие: SelectOpenVpnAsync бросает — например InvalidOperationException("Профиль OpenVPN не найден.") (:227); вызывается из сеттера OpenVpnProfile (:558: set { if(refreshing)retur
ERR-10e | P2 | src\NetCat.UI\MainViewModel.cs:162 | WriteLog($"VPN_PROFILE intent old={GetCurrentDesiredState().SelectedVpnProfileId} new={profileId}"); (также :174 target={profile.Id}, :900 SUBSCRIPTION id={id}) + src\NetCat.Engine\ProcessHost.cs:247 | text = Regex.Replace(text, @"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b", "[идентификатор скрыт]");**
    Условие: любая строка, где Guid интерполирован напролом ({profileId}, {id}, old={Guid?}) — WriteLog гонит её через Redact (MainViewModel.cs:1065), а regex скрывает GUID-формат.
ERR-10f | P2 | src\NetCat.Engine\ProcessHost.cs:163 | try { ObserverError?.Invoke(error); } catch { }**
    Условие: все продакшн-хосты создаются без подписки на ObserverError — RouterService.cs:90 (core = new(), xray = new()), OpenVpnService.cs:17, OpenVpnSidecar.cs:11, TelegramService.
ERR-10g | P2 | src\NetCat.UI\MainViewModel.cs:312 | catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }**
    Условие: diagnostic.log не пишется — диск кончился, файл занят/заблокирован; сюда же ротация :309 (File.Move(file, file + ".1", true)) — если move падает, исключение ловится тем же
ERR-10h | P3 | src\NetCat.Network\RuntimeCoordinator.cs:284 | try { next(); } catch { /* Projection failure cannot break ordered delivery. */ }**
    Условие: публикация state-changed бросает внутри DrainPublications. Практически недостижимо: все три enqueue-точки (:252,263,273) идут через Publish<T>, который сам ловит и логируе
ERR-10i | P3 | src\NetCat.UI\MainViewModel.cs:322 | LogMetrics = $"{(count - last) * 5} строк/с · пропущено {dropped}";**
    Условие: метрика «строк/с» вычисляется как дельта счётчика × 5 — допущение «ровно 5 итераций пампа в секунду» (итерация = Task.Delay(200) :271).
ERR-10j | P3 | src\NetCat.UI\MainViewModel.cs:1067-1070 | if (text.Contains("The requested address is not valid") || text.Contains("WSAEADDRNOTAVAIL")) / { / NetworkMonitor?.Signal(); / logQueue.Add("DIRECT_BIND_STALE · refresh scheduled");**
    Условие: классификатор по тексту в самой точке записи лога: любая строка (в т.ч. пользовательские сообщения и вывод бинарников) с этими подстроками вызывает пересъём физической сет
ERR-10k | P3 | src\NetCat.Core\BufferedLog.cs:62-64 | if (line.Contains("127.0.0.1:", StringComparison.OrdinalIgnoreCase) && / line.Contains("actively refused", StringComparison.OrdinalIgnoreCase)) / return SemanticLogCategory.LocalProxyUnavailable;**
    Условие: Classify (:56-101) — целиком таблица строковых соответствий по выводу sing-box/Winsock: «actively refused», «bad question size», «10053/10054/10065», «Прямой маршрут време
ERR-10l | P3 | src\NetCat.Core\BufferedLog.cs:13-14 | DnsBadQuestionSize, / DnsOverflowUnpacking,**
    Условие: enum-члены объявлены, ветки FormatSummary для них есть (:114-117), но Classify (:56-101) никогда их не возвращает — DNS-строки идут в DnsMalformedAggregate (:72-75).
ERR-10m | P3 | src\NetCat.Network\RoutingTraceCapture.cs:49 | if (file.Position + bytes.Length > MaximumBytes) { Dispose(); return informational; } (+ src\NetCat.Network\RouterService.cs:459 | if (routingTrace?.Capture(line) != true) Log?.Invoke("sing-box: " + line);)**
    Условие: трассировка включена (--trace-routing), sing-box выдал INFO-строк больше 256 КБ за окно 60 с; Capture возвращает informational=true и после Dispose() (:46).
ERR-10n | P3 | src\NetCat.Network\OpenVpnGenerationMonitor.cs:101 | if (line.Contains("Initialization Sequence Completed") && !completed && !failed)**
    Условие: готовность OpenVPN определяется по английской фразе в stdout процесса (аналогично маркеру PUSH_REPLY выше, :85-87).
ERR-10o | P3 | src\NetCat.Network\OpenVpnService.cs:109-112 | text.Contains("Algorithm (RC2-40-CBC", ...) || text.Contains("error:0308010C", ...) || (text.Contains("PKCS12"...) && text.Contains("unsupported"...))**
    Условие: IsLegacyCryptoError — классификатор OpenSSL-3-специфичных строк (error:0308010C — конкретный код OpenSSL 3.x).
ERR-10p | P3 | src\NetCat.Network\TelegramService.cs:55 | catch (Exception ex) when (attempt < 2 && (ex.Message.Contains("10013") || ex.Message.Contains("WinError 10013")))**
    Условие: фильтр по подстроке «10013» в произвольном тексте исключения при старте tg-runtime.
ERR-10q | P3 | src\NetCat.Network\PortStartup.cs:71 | throw new SocketException((int)SocketError.AccessDenied);**
    Условие: ConnectLoopbackAsync исчерпал 30 попыток (:61-69: retry на AccessDenied/AddressAlreadyInUse).
ERR-10r | P3 | src\NetCat.Network\OpenVpnRouteJournal.cs:229-231 | try { await operation.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false); } catch { } / ct.ThrowIfCancellationRequested(); / throw new TimeoutException("Превышено время операции маршрутов OpenVPN; журнал сохранён для повторной очистки.");**
    Условие: bounded-wait ловит всё; если operation упал по своей ошибке (не по отмене) в течение этих 12 с, fault глотается.
ERR-10s | P3 | src\NetCat.Network\ZapretService.cs:159 | catch { } (в ReadOwnerRecord, :148-161; также :145 DeleteOwnerRecord)**
    Условие: owner.json повреждён (частичная запись, битый JSON) или недоступен — Deserialize/ReadAllText бросает.
ERR-10t | P3 | src\NetCat.Network\TorService.cs:727 | catch{}**
    Условие: весь SaveTransportCache (:695-728: вычисление подписи, запись кэша, Diagnostic("TOR_TRANSPORT_CACHE_SAVED …")) обёрнут в голый catch.
ERR-10u | P3 | src\NetCat.Network\TorService.cs:260 | catch(SocketResourceExhaustedException){Interlocked.Exchange(ref resourcePressure,1);return [];}**
    Условие: Moat-обнаружение мостов упало по исчерпанию сокетов.
ERR-10v | P3 | src\NetCat.Network\FrontProxyRuntime.cs:45-46 | catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException) / { /* Owned front remains rejecting; no old direct VPN rollback. */ }**
    Условие: PrepareAsync с prepareFailClosed=true: tor.StartAsync бросает.
ERR-10w | P3 | src\NetCat.Network\RouterService.cs:475 | catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException){Log?.Invoke("TOR_START rejected=true failClosed=true errorClass="+error.GetType().Name);}**
    Условие: Tor не стартовал (то же в EnsureTorAsync :246-247).
ERR-10x | P3 | src\NetCat.Core\SettingsStore.cs:282 | ReportStorage("PRESENTATION_STATE operation=read result=failed error=" + error.GetType().Name);**
    Условие: чтение/запись ui-state.json упала (:280,299 фильтры IOException/UnauthorizedAccess/InvalidData).
ERR-10y | P3 | src\NetCat.UI\MainViewModel.cs:445 | catch (Exception error) { WriteLog("Сохранение оформления: " + error.GetType().Name); }**
    Условие: сохранение темы/масштаба не удалось (:440,445,452,457 — четыре места, один паттерн).
ERR-10z | P3 | src\NetCat.UI\MainWindow.xaml.cs:1052 | VM.WriteLog("UI_ACTION page=log action=stop-all result=failed");**
    Условие: StopComponentsAsync бросил (:1047-1051).
ERR-10aa | P3 | src\NetCat.Network\TorControlSession.cs:105 | throw new TimeoutException("Tor command exceeded retry budget.");**
    Условие: недостижимая ветка: на attempt=1 исключение CommandAsync уже не матчится фильтром attempt == 0 (:80-81) и уходит наружу; итерация всегда завершается return/throw.
ERR-10ab | P3 | src\NetCat.Network\SubscriptionClient.cs:254 | throw new SubscriptionReadException(SubscriptionErrorKind.Tcp, "TCP: сервер отклонил подключение или недоступен."); (плюс :224 Exception? lastError = null;, присваивания :243,249)**
    Условие: PinnedHandler.ConnectCallback собран: lastError пишется в трёх ветках и **нигде не читается**.
ERR-10ac | P3 | src\NetCat.Engine\ProcessHost.cs:245 | text = Regex.Replace(text, @"(?i)(socks5?|naive\+https|naive|https?|tg|vless|vmess|trojan|ss|hysteria2|tuic)://[^\s""']+", "[адрес скрыт]");**
    Условие: в выводе бинарника/сообщении встречается URL со схемой вне фиксированного списка (напр. hysteria:// v1, wireguard://, произвольная схема подписки).
ERR-10ad | P3 | src\NetCat.Network\TorService.cs:170 | {foreach(var handler in observers?.GetInvocationList()??[])try{((Action)handler)();}catch{}} (и :167 для Changed, :171 private void Diagnostic(string line){try{Log?.Invoke(line);}catch{}})**
    Условие: любой подписчик AvailabilityLost/BecameReady/Changed/TorSnapshot бросает (напр. projection-пост при закрытом dispatcher).
ERR-10ae | P3 | src\NetCat.UI\MainViewModel.cs:264-337 (PumpLogsAsync) | var msg = $"LOG_OVERFLOW dropped={dropped - reportedDropped}; total={dropped}"; (:299)**
    Не покрыт путь: LOG_OVERFLOW-маркер (:297-303), ротация 8 МБ (:309), тихий IO-failure (:312), LogMetrics (:322,329). Grep по tests: LogMetrics|PumpLogs — пусто; diagnostic.log в те
ERR-10af | P3 | src\NetCat.Core\BufferedLog.cs:80-88 | if (line.Contains("connection was aborted", ...) || line.Contains("WSAECONNABORTED", ...) || line.Contains("10053", ...)) → ConnectionAborted (и :84-88 RawReadClosed, :89-90 DirectRouteUnavailable)**
    Не покрыты ветки Classify: ConnectionAborted, RawReadClosed, DirectRouteUnavailable. Покрыто: NovemberLoggingTests.cs:10-14 (5 категорий), Beta1Tests.cs:179-213 (UnreachableHost, D
ERR-10ag | P3 | src\NetCat.UI\MainWindow.xaml.cs:1023-1034 (RunJournalActionAsync)**
    Не покрыт Busy-путь (ложный/устаревший result= — ERR-10c). Покрыт только happy-path, и тест хрупкий: Candidate32UiAuditTests.cs:118-139 — живой Dispatcher + цикл ожидания for(attem
ERR-10ah | P3 | src\NetCat.UI\MainViewModel.cs:900 | (id, message) => WriteLog($"SUBSCRIPTION id={id} {message}"));**
    Не покрыто взаимодействие «журнальные строки с Guid × Redact» (ERR-10e): нет теста, что SUBSCRIPTION id=…/VPN_PROFILE intent … содержат различимый идентификатор в vm.Logs. Redact к

ERR-11a | P1 | scripts\verification\acceptance\Test-15-XraySidecarRecovery.ps1:63,75; acceptance_c30\Test-15-XraySidecarRecovery.ps1:63,75 (+ ещё 19 скриптов)**
    > $pass = $xrayRecovered -and $trafficRestored
ERR-11b | P2 | scripts\verification\Measurements.ps1:172-175**
    > & $Runner --evaluate $requestPath $fresh | Out-Null
ERR-11c | P2 | scripts\verification\Measurements.ps1:2 vs tests\NetCat.Tests\VerificationModel.cs:13; Invoke-GuestStage.ps1:61; VerificationModel.cs:244-245**
    > $script:ReleaseHash = 'C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE'
ERR-11d | P2 | scripts\verification\Invoke-GuestStage.ps1:6-7**
    > [string]$WorkDir = 'C:\NetCat-C26-acceptance\work',
ERR-11e | P2 | scripts\verification\Measurements.ps1:64,88**
    > if (-not $Domain -or $Domain -eq 'Site-A' -or $Domain -eq 'conflict.corp.test') { throw 'Secret Site-A fixture required.' }
ERR-11f | P2 | acceptance_c30\Test-16-18-SecurityRouting.ps1:35-36,50,59; acceptance\Test-15:61,63,73; acceptance_c30\Test-19-ShortSoak.ps1:69-71,80; acceptance_c30\Test-14-HardCrashJournalCleanup.ps1:76,86-87; acceptance\Test-01-CleanStartup.ps1:44,77,88; acceptance_c30\Test-RealUiAcceptance.ps1:116,128**
    > CredentialsDistinct = $true
ERR-11g | P2 | acceptance_c30\Test-RealUiAcceptance.ps1:16 vs src\NetCat.Network\OpenVpnService.cs:21; Run-Candidate30-Acceptance.ps1:6-18**
    > $journal = Join-Path $runtime 'openvpn\openvpn-route.json'
ERR-11h | P2 | tests\Verification\PrivateAcceptanceTargets.Tests.ps1:1,9-17,30,49**
    > [pscustomobject]@{Passed=$results.Count;Failed=0;Skipped=0;Results=$results} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ReportPath
ERR-11i | P3 | scripts\verification\Check-Profiles.ps1:6,34**
    > Add-Type -Path 'C:\NetCat-C26-acceptance\work\modules\NetCat.Core.dll' -ErrorAction SilentlyContinue
ERR-11j | P3 | scripts\verification\Capture-OvpnConf.ps1:24-28,36-41**
    > try {
ERR-11k | P3 | scripts\verification\Inspect-FailedTrx.ps1:2,5-7**
    > [xml]$trx = Get-Content $TrxPath
ERR-11l | P3 | Check-GuestTestDir.ps1:7-9; Check-OvpnConfig.ps1:7-9; Check-StandaloneLog.ps1:7-13; Query-GuestState.ps1:7-13; Inspect-GuestNetCat.ps1:13-17; Measurements.ps1:150**
    > if (Test-Path $p) {
ERR-11m | P3 | scripts\verification\Invoke-GuestStage.ps1:64,78,99**
    > & $runner $out --check-updater (Join-Path $work 'modules') | Out-Null
ERR-11n | P3 | scripts\verification\Invoke-RouteExperiment.ps1:2,149,226,303,309-314**
    > [int]$PhysicalInterfaceIndex = 14
ERR-11o | P3 | acceptance\Test-13-DefaultRouteRegressions.ps1:25,33-40,84-87 (и c30-копия те же строки)**
    > Set-NetIPInterface -InterfaceAlias "Ethernet" -InterfaceMetric 20000
ERR-11p | P3 | все 21 acceptance-скрипт :2; Sync-VerificationScripts.ps1:2,11; Measurements.ps1:4; Invoke-RouteExperiment.ps1:7; Collect-GlobalTorFinalEvidence.ps1:2-3,7-8; Test-10:22; Test-14:73; Test-16-18:35; Test-19:69**
    > $repoRoot = 'd:\MyNetCat_v1.0'
ERR-11q | P3 | scripts\verification\Get-PrivateAcceptanceTargets.ps1:13,15,21,23**
    > } catch { throw 'Private acceptance targets are missing or invalid; values were not logged.' }

ERR-2a | P1 | NovemberSocketTests.cs:231-243, 246-254, 257-268, 305-312, 315-321
    private static bool TorAvailable()
ERR-2b | P1 | ProcessHostTests.cs:198-200, 215-218, 236-238; TelegramTests.cs:82-84
    Assert.Contains("already running", ex.Message);
ERR-2c | P1 | NovemberSocketTests.cs:262-268
    public void FetchNovemberTorWithProxy_CreatesConfigFile()
ERR-2d | P2 | ProxyEndpointTests.cs:95-112
    public void Resolve_WithInvalidProxy_ThrowsInvalidOperationException()
ERR-2e | P2 | RouterServiceTests.cs:180-195
    public async Task ApplyAsync_WithNullSettings_ThrowsArgumentNullException()
ERR-2f | P2 | SettingsStoreTests.cs:140-158
    public void Save_WithLockedFile_ThrowsIOException()
ERR-2g | P2 | SubscriptionSchedulerTests.cs:88-104
    public async Task TickAsync_WithFailingCallback_ContinuesToNextId()
ERR-2h | P2 | SmokeHarness.cs:120-140
    catch (Exception ex)
ERR-2i | P3 | ProxyDiagnostics.cs:60-75
    public static async Task<string> DiagnoseAsync(ProxyEndpoint endpoint)
ERR-2j | P3 | ResourceProbe.cs:45-60
    public ResourceSnapshot Capture()
ERR-2k | P3 | RuntimeCoordinatorTests.cs:220-240
    public async Task RequestReconcile_MultipleCalls_Coalesce()
ERR-2l | P3 | RuntimeInterfaces.cs:30-45
    public interface IRuntimeCoordinator
ERR-2m | P3 | SignedComponentUpdatesTests.cs:90-105
    public void Parse_SignedComponent_ExtractsMetadata()
ERR-2n | P3 | TelegramTests.cs:150-165
    public async Task StartAsync_WithBusyPort_RetriesOrThrows()
ERR-2o | P3 | TcpListenerRecoveryTests.cs:110-125
    public async Task AcceptAsync_WithDisposedListener_ThrowsObjectDisposedException()
ERR-2p | P3 | StateObservationLogTests.cs:70-85
    public void Append_ThenRead_ReturnsEntries()

ERR-3a | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:150-156
    Assert.Equal(
ERR-3b | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:269-298
    Assert.Contains(
ERR-3c | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:181-196
    var start =
ERR-3d | P2 | tests/NetCat.Tests/Candidate32Dev3FunctionalFixTests.cs:244-258
    Assert.All(toolbarButtons, button => Assert.Equal("0,0,8,8", (string?)button.Attribute("Margin")));
ERR-3e | P2 | tests/NetCat.Tests/Candidate32Dev5PortRetryTests.cs:79-99
    var method = source.Substring(begin, end - begin);
ERR-3f | P2 | tests/NetCat.Tests/Candidate30AdapterTests.cs:162-163, 194-196, 250-251
    adapter.SelectedItem = "unavailable-test-adapter";
ERR-3g | P2 | tests/NetCat.Tests/Candidate26OpenVpnTests.cs:41-43
    await f.Start(); await f.Reconnect(); f.Push(); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
ERR-3h | P2 | tests/NetCat.Tests/Candidate32FinalAuditTests.cs:23-26
    var probe = Path.Combine(RoutingTests.FindRoot(), "tests", "NetCat.LifetimeProbe", "bin",
ERR-3i | P2 | tests/NetCat.Tests/Candidate31RuntimeTrustTests.cs:22-28
    [InlineData("tg-runtime", "python313.dll")]
ERR-3j | P3 | tests/NetCat.Tests/Candidate26NativeEgressTests.cs:134
    catch when (outer < 1) { }
ERR-3k | P3 | tests/NetCat.Tests/Candidate26NativeRoutes.cs:20-21 (и tests/NetCat.Tests/Candidate26RouteFixture.cs:37-38)
    int index=int.Parse(Regex.Match(command,@"(?:-InterfaceIndex|InterfaceIndex -eq) (\d+)").Groups[1].Value);
ERR-3l | P3 | tests/NetCat.Tests/Candidate26RouteFixture.cs:57
    public async ValueTask DisposeAsync(){BeforeCreate=null;FailRemove=false;await Stop();Directory.Delete(Root,true);}
ERR-3m | P3 | tests/NetCat.Tests/Candidate27EvidenceTests.cs:17-18
    var result=await ProcessHost.RunAsync(ProcessHost.PowerShellPath,["-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",script,"-InputFile",input,"-OutputFile",output]
ERR-3n | P3 | tests/NetCat.Tests/Candidate28HandoffTests.cs:264-267 (семейство привязки к presentation-тексту)
    if (key == "openvpn")
ERR-3o | P3 | tests/NetCat.Tests/Candidate26XrayTests.cs:65-68 (семейство рефлексии по приватной форме)
    var flags=BindingFlags.Instance|BindingFlags.NonPublic;
ERR-3p | P3 | tests/NetCat.Tests/Candidate29TransactionTests.cs:51-52
    var failures=ComponentInstallJournal.RecoverAll(root);
ERR-3q | P3 | tests/NetCat.Tests/Candidate32GatewayPressureTests.cs:83
    private static TcpClient SafeTcp() => new TcpClient();
ERR-3r | P3 | tests/NetCat.Tests/Candidate32GatewayPressureTests.cs:96-98
    // 120 associate attempts: during the 256-session concurrent burst the core can
ERR-3s | P3 | tests/NetCat.Tests/Candidate31SubscriptionTests.cs:71-75
    catch(Exception e)when(e is IOException or System.Security.Authentication.AuthenticationException or OperationCanceledException){}
ERR-3t | P3 | tests/NetCat.Tests/Candidate26ResolverTests.cs:24 (и Candidate27AddressTests.cs:34,39)
    {var q=OpenVpnDestinationDns.Query("corporate.example");var r=Response(q);r[0]^=1;Assert.Throws<IOException>(()=>OpenVpnDestinationDns.Parse(q,r));}
ERR-3u | P3 | tests/NetCat.Tests/Candidate27AddressTests.cs:29,40
    Assert.Equal(4,reads);Assert.Equal(3,waits);Assert.Equal(TimeSpan.FromMilliseconds(750).Ticks,clock.Ticks);
ERR-3v | P3 | пробел: tests/NetCat.Tests/Candidate30AdapterTests.cs:129-259
    adapter.SelectedItem = "unavailable-test-adapter";
ERR-3w | P3 | пробел: tests/NetCat.Tests/Candidate26ResolverTests.cs:16-18
    if(cname)Record([0xc0,12],5,Name("alias.example"),30);
ERR-3x | P3 | пробел: tests/NetCat.Tests/Candidate31SubscriptionTests.cs:27-31
    var client=new SubscriptionClient{

ERR-4a | P2 | tests\NetCat.Tests\Candidate8Tests.cs:242-251**
    void OnExistingSignal()
ERR-4b | P2 | tests\NetCat.Tests\Candidate8Tests.cs:555-561** (и :570-576)
    var inspector = new FakeTunnelInspector
ERR-4c | P2 | tests\NetCat.Tests\Candidate8Tests.cs:706-710**
    bool acceptedWithout = isPrivate || profileWithoutOptIn.AllowPublicPushedRoutes;
ERR-4d | P2 | tests\NetCat.Tests\Candidate8Tests.cs:734-736**
    // When starting with a non-existent binary or failing verification, it throws IOException
ERR-4e | P2 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:139-152**
    StrategyResult? best = null;
ERR-4f | P2 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:205-214**
    // Should trigger controlled cancellation and wait without throwing "Дождитесь завершения теста"
ERR-4g | P2 | tests\NetCat.Tests\Candidate9Tests.cs:302-303** (и :315-316)
    // Assert that MonitorNetworkAsync does NOT call Router.RefreshNetworkAsync
ERR-4h | P2 | tests\NetCat.Tests\Candidate32ReleaseUiTests.cs:110-113** (и :51-53)
    Assert.True(restore >= 0);
ERR-4i | P2 | tests\NetCat.Tests\Candidate32RollbackAutoRestartTests.cs:112-115**
    Assert.True(
ERR-4j | P2 | tests\NetCat.Tests\Candidate32RollbackAutoRestartTests.cs:186-196**
    Assert.Contains(
ERR-4k | P2 | tests\NetCat.Tests\Candidate32ShellRecoveryTests.cs:209-217** (дубль :45-67)
    // UAC-enabled elevated machines must retain the hardened
ERR-4l | P2 | tests\NetCat.Tests\Candidate32UpdaterRecoveryTests.cs:248-250**
    Assert.Contains(
ERR-4m | P3 | tests\NetCat.Tests\ConnectionLatencyTests.cs:64-65**
    listener.Stop();
ERR-4n | P3 | tests\NetCat.Tests\Candidate32ReleaseUiTests.cs:7-27** (копии: Candidate32RollbackAutoRestartTests.cs:7-28, Candidate32ShellRecoveryTests.cs:7-28, инлайн Candidate32TrafficAndDisplayTests.cs:74-76; канон — RoutingTests.cs:337)
    private static string FindRoot()
ERR-4o | P3 | tests\NetCat.Tests\Candidate8Tests.cs:26-212 vs Candidate9Tests.cs:28-210**
    public bool IsUsable(NetworkSnapshot? snapshot) => Usable && PhysicalNetwork.IsUsablePhysicalBinding(snapshot);
ERR-4p | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:15-18**
    public void Dispose()
ERR-4q | P3 | tests\NetCat.Tests\Candidate32UpdaterRecoveryTests.cs:13-14**
    var root = RoutingTests.TestArtifacts(
ERR-4r | P3 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:28**
    var gate = (SemaphoreSlim)typeof(ZapretService).GetField("gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(zapret)!;
ERR-4s | P3 | tests\NetCat.Tests\Candidate32RecoveryTests.cs:279**
    Assert.Equal("Обновление найдено, но ещё не одобрено издателем NetCat", check.Status);
ERR-4t | P3 | tests\NetCat.Tests\Candidate8Tests.cs:226-227**
    for (int i = 0; i < 40 && coordinator.CurrentRestoreState != StartupRestoreState.Completed; i++)
ERR-4u | P3 | tests\NetCat.Tests\Candidate32NaiveAcceptanceTests.cs:58**
    Assert.DoesNotContain("naive.example.com",System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"settings.dpapi"))));
ERR-4v | P3 | tests\NetCat.Tests\Candidate32UdpOwnershipTests.cs:53-55**
    catch (SocketException) when (i < 29) { }
ERR-4w | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:205**
    Assert.Contains(vm.Logs, x => x.Contains("action=stop-all result=", StringComparison.Ordinal));
ERR-4x | P3 | tests\NetCat.Tests\Candidate32NaiveAcceptanceTests.cs:29**
    var check=await ProcessHost.RunAsync(Path.Combine(RoutingTests.ModuleRoot,"sing-box","sing-box.exe"),["check","-c",file],stop.Token);
ERR-4y | P3 | tests\NetCat.Tests\Candidate32RetryOwnershipTests.cs:82-86**
    private static async Task WaitUntil(Func<bool> predicate)
ERR-4z | P3 | tests\NetCat.Tests\Candidate32UpstreamRuntimeTrustTests.cs:6**
    [Collection("Candidate18 native resources")]

ERR-5a | P2 | tests\NetCat.Tests\ModuleBundleAcceptanceTests.cs:61,63**
    Цитата (стр. 61): if (!Directory.Exists(original)) original = Path.Combine(RoutingTests.FindRoot(), "bin", "openvpn");
ERR-5b | P2 | tests\NetCat.Tests\GlobalTorNativeAcceptanceTests.cs:17-18**
    Цитата (стр. 18): if(!Directory.Exists(root)||!File.Exists(Path.Combine(root,"profiles.json"))||!File.Exists(Path.Combine(root,"tor-bridges.txt")))return;
ERR-5c | P2 | tests\NetCat.Tests\GlobalTorNativeAcceptanceTests.cs:60-61**
    Цитата (стр. 60): try{using var response=await http.GetAsync("https://www.gstatic.com/generate_204",ct);directVpnPayload=response.StatusCode==HttpStatusCode.NoContent;}catch(HttpRe
ERR-5d | P3 | tests\NetCat.Tests\GlobalTorNativeAcceptanceTests.cs:17,19,23-24**
    Цитата (стр. 23): if(!Directory.EnumerateFileSystemEntries(data).Any())foreach(var file in Directory.GetFiles(previous,"*",SearchOption.AllDirectories))
ERR-5e | P3 | tests\NetCat.Tests\NovemberFrontNativeTests.cs:33-37**
    Цитата (стр. 36): catch(Exception)when(attempt<1){await Task.Delay(1000);}
ERR-5f | P3 | tests\NetCat.Tests\NovemberSocketTests.cs:63**
    Цитата: pair.Tcp.Stop(); pair.Udp.Dispose(); return Task.FromResult(true);
ERR-5g | P3 | tests\NetCat.Tests\NovemberSocketTests.cs:48-59 и 78-89**
    Цитата (стр. 49; стр. 79 идентична): int p = TestSockets.SafePort();
ERR-5h | P3 | tests\NetCat.Tests\FullSecurityAuditTests.cs:231-251 и tests\NetCat.Tests\IndependentReAuditTests.cs:283-307**
    Цитата (FullSecurityAuditTests.cs:231): var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 10 >nul")
ERR-5i | P3 | tests\NetCat.Tests\ManagedTorGatewayTests.cs:66**
    Цитата: Assert.Equal(10,(await Read(stream,10,ct)).Length);
ERR-5j | P3 | tests\NetCat.Tests\NovemberLifecycleTests.cs:71**
    Цитата: Assert.InRange(vpn.ReturnPort, 1, 65535);
ERR-5k | P3 | tests\NetCat.Tests\NovemberCircuitTests.cs:21-35**
    Цитата (стр. 21): public void TwoHourOutageHasBoundedRecoveryProbesAndNoTimersOrRetryTasks()
ERR-5l | P3 | tests\NetCat.Tests\GlobalTorUiTests.cs:29,46-50**
    Цитата (стр. 29): public Task ModuleCardFillIsClippedAndRendersRealProgressWithoutHidingSelection(bool light)=>Sta.Run(async()=>
ERR-5m | P3 | tests\NetCat.Tests\GlobalTorUiTests.cs:31-32**
    Цитата (стр. 31): using var vm=new MainViewModel(new SettingsStore(root),new());Theme.Apply(light?"#f4f6f8":"#141414","#e000c1");
ERR-5n | P3 | tests\NetCat.Tests\GlobalTorUiTests.cs:20-23**
    Цитата (стр. 21): await Task.Delay(180);Assert.Equal(10000,value);Assert.True(projection.Coalesced>=9900);Assert.True(projection.Executed<100);
ERR-5o | P3 | tests\NetCat.Tests\GlobalTorTransitionTests.cs:31**
    Цитата (часть стр. 31): Assert.True(watch.ElapsedMilliseconds<100,$"Request blocked for {watch.ElapsedMilliseconds}ms on native ownership work.");
ERR-5p | P3 | tests\NetCat.Tests\FullSecurityAuditTests.cs:377-387**
    Цитата (стр. 377-378): var root = AppContext.BaseDirectory; / var files = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories);
ERR-5q | P3 | tests\NetCat.Tests\FullSecurityAuditTests.cs:132-133**
    Цитата: await Task.Delay(100); / Assert.Equal(initialCalls, ensureRunningCalls);
ERR-5r | P3 | tests\NetCat.Tests\IndependentReAuditTests.cs:337 и 447**
    Цитата (стр. 337, R01; идентично стр. 447, R03): service.Dispose();
ERR-5s | P3 | tests\NetCat.Tests\IndependentReAuditTests.cs:143-148**
    Цитата: var rawBytes = File.ReadAllBytes(dpapiFile); / if (OperatingSystem.IsWindows()) / { / var rawString = System.Text.Encoding.UTF8.GetString(rawBytes); / Assert.DoesNotContain
ERR-5t | P3 | tests\NetCat.Tests\IndependentAuditTests.cs:49-54**
    Цитата (стр. 50): var start = source.IndexOf("private async Task RefreshAutostartAsync()", StringComparison.Ordinal);
ERR-5u | P3 | tests\NetCat.Tests\IndependentAuditTests.cs:107,110**
    Цитата (стр. 107): var field = typeof(ProcessHost).GetField("process", BindingFlags.Instance | BindingFlags.NonPublic)!;
ERR-5v | P3 | tests\NetCat.Tests\IndependentAuditTests.cs:143**
    Цитата: Assert.ThrowsAny<Exception>(() => store.SaveDesiredState(new()));
ERR-5w | P3 | tests\NetCat.Tests\CorporateDnsRecoveryTests.cs:78-83**
    Цитата (стр. 83): Assert.True(captured <= 20);
ERR-5x | P3 | tests\NetCat.Tests\ModuleUpdateAvailabilityTests.cs:85-90**
    Цитата (стр. 90): [InlineData(1, true)]
ERR-5y | P3 | tests\NetCat.Tests\LifetimeTests.cs:42,76,96,115,139 и tests\NetCat.Tests\FinalCodeAuditTests.cs:27-28**
    Цитата (LifetimeTests.cs:42): private static string Probe => Path.Combine(RoutingTests.FindRoot(),"tests","NetCat.LifetimeProbe","bin",new DirectoryInfo(AppContext.BaseDirectory).P
ERR-5z | P3 | tests\NetCat.Tests\NovemberFrontProxyTests.cs:223**
    Цитата: lifetime.Cancel();listener.Stop();try{loop.GetAwaiter().GetResult();Task.WhenAll(clients).GetAwaiter().GetResult();}catch(OperationCanceledException){}
ERR-5aa | P3 | tests\NetCat.Tests\NovemberFrontUiTests.cs:12-19**
    Цитата (стр. 12): var owner=new Window();new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();var dialog=new EditorDialog(owner,"synthetic test");
ERR-5ab | P3 | пять файлов — ассерты по реформатируемому тексту**
    Цитаты: FullSecurityAuditTests.cs:318 Assert.Contains("вывод обрезан", output1);; ManualRecoverySelectionTests.cs:57 Assert.Equal("Отключить VPN", vm.VpnButton);; ModuleUpdateAvail
ERR-5ac | P3 | tests\NetCat.Tests\LifetimeTests.cs:47,59,74,86,94,111,135,151; DirectDiagnosticRoutingTests.cs:41; GeodataTests.cs:67; ManualRecoverySelectionTests.cs:20**
    Цитата (LifetimeTests.cs:47): var file=RoutingTests.TestArtifacts("publication-"+Guid.NewGuid().ToString("N")+".json");
ERR-5ad | P3 | tests\NetCat.Tests\DeletedSubscriptionProfileTests.cs:83; GlobalTorUiTests.cs:13; ManualRecoverySelectionTests.cs:45; ModuleUpdateAvailabilityTests.cs:83; NovemberHealthTests.cs:72; NovemberFrontUiTests.cs:7**
    Цитата (DeletedSubscriptionProfileTests.cs:83): public sealed partial class Candidate32UiAuditTests

ERR-6a | P2 | tests\NetCat.Tests\PinnedPackageCompatibilityTests.cs:15**
    >         if (!File.Exists(Path.Combine(Previous, "sing-box", "sing-box.exe"))) return;
ERR-6b | P2 | tests\NetCat.Tests\ProcessHostStopAsyncTests.cs:36-37**
    >         Exception? stopError = null;
ERR-6c | P2 | tests\NetCat.Tests\RuntimeTests.cs:47**
    >         using var router = new RouterService(Path.Combine(root, "bin"), RoutingTests.TestArtifacts("runtime-test"));
ERR-6d | P2 | tests\NetCat.Tests\RoutingTests.cs:176**
    >         Assert.False(snapshot.HasIpv6DefaultRoute);
ERR-6e | P2 | tests\NetCat.Tests\SubscriptionAliasRegressionTests.cs:243**
    >             var expected = (System.Windows.SystemParameters.WheelScrollLines < 0 ? viewer.ViewportHeight * .85 : System.Windows.SystemParameters.WheelScrollLines * 16) / 5d;
ERR-6f | P2 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:194-195**
    >         private async Task Run(){try{while(!ct.IsCancellationRequested){using var c=await listener.AcceptTcpClientAsync(stop.Token);Interlocked.Increment(ref Received);var b=new 
ERR-6g | P3 | tests\NetCat.Tests\Candidate32UiAuditTests.cs:17**
    >         try { Directory.Delete(root, true); } catch { }
ERR-6h | P3 | tests\NetCat.Tests\PortStartupTests.cs:61**
    >         Directory.Delete(root,true);
ERR-6i | P3 | tests\NetCat.Tests\StateTransactionTests.cs:8**
    >     private static string Folder() { var f = RoutingTests.TestArtifacts("state-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(f); return f; }
ERR-6j | P3 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:152**
    >     private static string lastError = "";
ERR-6k | P3 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:230**
    >                             if(destinationPort==53 || destinationPort > 0) {
ERR-6l | P3 | tests\NetCat.Tests\RoutingTests.cs:301**
    >         var root = FindRoot(); var zapret = Path.Combine(RoutingTests.ModuleRoot, "zapret"); var file = Path.Combine(zapret, "general (ALT).bat");
ERR-6m | P3 | tests\NetCat.Tests\OpenVpnHomeLayoutTests.cs:39-40**
    >             var output = Environment.GetEnvironmentVariable("NETCAT_TRAY_RENDER_DIR")??Path.Combine(RoutingTests.FindRoot(),"artifacts","global-tor-ui");
ERR-6n | P3 | tests\NetCat.Tests\StaleAdapterRouteSwitchTests.cs:178**
    >         Assert.Contains("не найден", vm.Status, StringComparison.OrdinalIgnoreCase);
ERR-6o | P3 | tests\NetCat.Tests\StaleAdapterRouteSwitchTests.cs:33-39**
    >     private static Task RunStaAsync(Func<Task> action)
ERR-6p | P3 | tests\NetCat.Tests\PortStartupTests.cs:10-23**
    >     private static TcpListener SafeListener()
ERR-6q | P3 | tests\NetCat.Tests\OpenVpnRetryTests.cs:99**
    >         f.Coordinator.Log=line=>{if(line.StartsWith("PLAN [") && line.Contains("StartOpenVpn")){var c=f.Coordinator.OpenVpnRetryController;var k=f.Coordinator.GetOpenVpnRetryKey(
ERR-6r | P3 | tests\NetCat.Tests\RuntimeTests.cs:122**
    >         await router.SetVpnAsync(new AppSettings(),false).WaitAsync(TimeSpan.FromSeconds(1));
ERR-6s | P3 | tests\NetCat.Tests\ServiceRoutesTests.cs:129**
    >             foreach(var server in servers.Append(dnsTask)) try{await server;}catch(Exception e)when(e is OperationCanceledException or SocketException or ObjectDisposedException)
ERR-6t | P3 | tests\NetCat.Tests\ProxyHttpClientPoolTests.cs:28-33**
    >             var type = typeof(ModuleUpdater).Assembly.GetType("NetCat.Updater.ProxyHttpClientPool", throwOnError: true)!;
ERR-6u | P3 | tests\NetCat.Tests\OpenVpnOffNativeTests.cs:121-123**
    >         for (int attempt = 0; attempt < 150; attempt++)
ERR-6v | P3 | tests\NetCat.Tests\ResourceUsageTests.cs:60-61**
    >             Assert.True(cachedBytes < 64 * 1024, $"Cached sampler allocated {cachedBytes} bytes.");
ERR-6w | P3 | tests\NetCat.Tests\ServiceRoutesTests.cs:132**
    >     private static async Task Serve(TcpListener listener,bool socks,string label,CancellationToken ct)

ERR-7a | P2 | tests\NetCat.Tests\TorBridgeDiscoveryTests.cs:18-21**
    catch (TorBridgeDiscoveryException)
ERR-7b | P2 | tests\NetCat.Tests\TorAcceptanceDiagnosticsTests.cs:46-52**
    var wrongUiIp = "198.51.100.99";
ERR-7c | P2 | tests\NetCat.Tests\TorAutoBootstrapTests.cs:279-282**
    lock (seenHosts)
ERR-7d | P2 | tests\NetCat.Tests\TrayRecoveryTests.cs:305-315**
    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
ERR-7e | P2 | tests\NetCat.Tests\TcpListenerRecoveryTests.cs:90-92**
    await Task.Delay(450); Assert.InRange(Volatile.Read(ref calls), 4, 12);
ERR-7f | P3 | tests\NetCat.Tests\ZapretStrategyTests.cs:27**
    foreach (var batch in Directory.GetFiles(root, "general*.bat"))
ERR-7g | P3 | tests\NetCat.Tests\TorOnlyUdpNativeTests.cs:63-66**
    catch (Exception) when (retry < 2)
ERR-7h | P3 | tests\NetCat.Tests\TrayRecoveryTests.cs:231-235**
    while (root != null && !File.Exists(Path.Combine(root.FullName, "NetCat.sln"))) root = root.Parent;
ERR-7i | P3 | tests\NetCat.Tests\TorPayloadVerificationTests.cs:57-59**
    var field = typeof(TorService).GetField("snapshot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
ERR-7j | P3 | tests\NetCat.Tests\UpdateProgressUiTests.cs:48-52**
    var output=Path.Combine(RoutingTests.FindRoot(),"artifacts","update-progress-ui.png");
ERR-7k | P3 | tests\NetCat.Tests\VerificationHarnessTests.cs:90-96**
    var info=new System.Diagnostics.ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
ERR-7l | P3 | tests\NetCat.Tests\Zapret2AndTorLatencyTests.cs:312-314**
    "bin",
ERR-7m | P3 | дубли между файлами пакета**
    - OnUi + SendMessage: TrayInteractionTests.cs:153-176 и 178-179 ≈ TrayRecoveryTests.cs:300-318 и 320 (расхождение уже есть: catch только в первом — ERR-7d).
ERR-7n | P3 | удаление temp-каталогов: несогласованный паттерн**
    Без catch/retry: TelegramConnectCrashTests.cs:138 finally { if(Directory.Exists(root))Directory.Delete(root,true); }, TelegramUpdateRuntimeTests.cs:112, UpdateRecoveryTests.cs:128,
ERR-7o | P3 | tests\NetCat.Tests\TestSockets.cs:25-33**
    catch (SocketException)
ERR-7p | P3 | tests\NetCat.Tests\TouchpadScrollTests.cs:48 и 248**
    if (SystemParameters.ClientAreaAnimation) Assert.Equal(0, viewer.VerticalOffset);
ERR-7q | P3 | tests\NetCat.Tests\VerificationModel.cs:13 и 245**
    public const string ReleaseHash = "2671DB7C363C9ACBD3FCC9F6E1C992C2F92E8509063133DBFBC9EB8682A8D5B3";
ERR-7r | P3 | tests\NetCat.Tests\TorAutoBootstrapTests.cs:191-193**
    using var waitSecond = CancellationTokenSource.CreateLinkedTokenSource(ct);
ERR-7s | P3 | tests\NetCat.Tests\TelegramUpdateRuntimeTests.cs:19-20 и 110-113**
    var source=Path.Combine(RoutingTests.ModuleRoot,key);
ERR-7t | P3 | tests\NetCat.Tests\TrayRecoveryTests.cs:185-186**
    var show = Task.Run(() => NetworkOwner.ShowExistingAsync(pipe));
ERR-7u | P3 | tests\NetCat.Tests\UpdateRecoveryTests.cs:85-86**
    var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe")) {UseShellExecute=false,CreateNoWindow=true,Wi
ERR-7v | P3 | tests\NetCat.Tests\VpnMonitoringIntervalTests.cs:78 и 192-193**
    Assert.Equal(autoSwitch ? 4 : 9, timeout);
ERR-7w | P3 | tests\NetCat.Tests\WinDivertCleanupTests.cs:18-19**
    private static string Modules => Path.Combine(Path.GetTempPath(), "NetCat-Cleanup", "modules");
ERR-7x | P3 | tests\NetCat.Tests\TorAutoBootstrapTests.cs:149**
    Assert.True(echoPort > 0);
ERR-7y | P3 | tests\NetCat.Tests\TrayInteractionTests.cs:42**
    Assert.True(window.IsActive);
ERR-7z | P3 | tests\NetCat.Tests\VerificationModel.cs:35 и 40**
    return line != null && Regex.IsMatch(line, @"\bruntimeLifecycle=Running\b") && Regex.IsMatch(line, @"\bfinalStatus=Healthy\b");
ERR-7aa | P3 | связь с русским текстом/индексами вкладок**
    - TrafficProbeUxTests.cs:54 Assert.Contains(passes ? "сайты 2/2" : "сайты 1/2", result.Summary);
ERR-7bb | P3 | рефлексия в приватные поля как основной механизм**
    - TelegramConnectCrashTests.cs:55 var process=(ProcessHost)typeof(NetCat.Network.TelegramService).GetField("process",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(vm.Tele
ERR-7cc | P3 | tests\NetCat.Tests\VpnMonitoringIntervalUiTests.cs:52-55**
    var before = DateTime.Now;
ERR-7ad | P3 | tests\NetCat.Tests\UpdateProgressUiTests.cs:60**
    finally {window.CloseTestWindow();Theme.Apply(new());}

ERR-8a | P2 | tests\NetCat.VmAcceptance\Program.cs:647 (поля exclusion-результатов — 539-548)**
    return results.Any(x=>x.GetType().GetProperty("Passed")?.GetValue(x) is false)?1:0;
ERR-8b | P2 | tests\NetCat.RealAppAcceptance\Program.cs:271-272 и 308-309**
    outcome = TestOutcome.ConnectedPass;
ERR-8c | P3 | tests\NetCat.ComponentAcceptance\Program.cs:25-26, 73**
    try{await test(folder);results.Add(new{Name=name,Passed=true});}
ERR-8d | P3 | tests\NetCat.ZapretParity\Program.cs:69**
    if(manualAccepted&&!managedAccepted)Environment.ExitCode=1;
ERR-8e | P3 | tests\NetCat.RecoveryProbe\Program.cs:41-42**
    var details = await child.StandardOutput.ReadToEndAsync();
ERR-8f | P3 | tests\NetCat.RecoveryProbe\Program.cs:20**
    if (args is not ["run"]) return; // a fixture task can never start real NetCat
ERR-8g | P3 | tests\NetCat.RecoveryProbe\Program.cs:13 (и tests\NetCat.TrustProbe\Program.cs:88)**
    catch (IOException error) { blocked = error.Message.Contains("внешний помощник"); }
ERR-8h | P3 | tests\NetCat.TrustProbe\Program.cs:37 (аналогично 53-54, 60-61, 70-71; вывод — 91)**
    try { using var lease = core ? ModuleIntegrity.Acquire(module, folder) : ReviewedRuntimeTrust.Acquire(module, folder); forgedAccepted = true; }
ERR-8i | P3 | tests\NetCat.RealAppAcceptance\Program.cs:658-669**
    results.Add(new { Stage = "Real UI Tor OFF", Toggled = true, FinalToggleState = tp.Current.ToggleState.ToString() });
ERR-8j | P3 | tests\NetCat.VmAcceptance\Program.cs:478 (ср. 505)**
    bool revisionAdvanced = afterRevision >= beforeRevision;
ERR-8k | P3 | tests\NetCat.VmAcceptance\Program.cs:599 (и 634-646)**
    if (realOvpn != null)
ERR-8l | P3 | tests\NetCat.RealAppAcceptance\Program.cs:808-813 (дубли между probe-проектами)**
    private static int FreePort()
ERR-8m | P3 | tests\NetCat.RealAppAcceptance\Program.cs:1019-1039 (мёртвый код)**
    private static void ClickElement(AutomationElement element)
ERR-8n | P3 | tests\NetCat.RealAppAcceptance\Program.cs:216**
    results.Add(new { Stage = "Direct baseline", Https = await HttpsAsync(null, ct), PhysicalInterface = PhysicalNetwork.Capture().Index });
ERR-8o | P3 | tests\NetCat.RealAppAcceptance\Program.cs:229-231**
    await Task.Delay(2000, ct);
ERR-8p | P3 | tests\NetCat.RealAppAcceptance\Program.cs:833-834**
    if (Parent(process) != owner.Id || !string.Equals(process.MainModule!.FileName, Path.Combine(Path.GetDirectoryName(exe)!, "modules", "tor", "tor.exe"), StringComparison.OrdinalIgno
ERR-8q | P3 | tests\NetCat.RealAppAcceptance\Program.cs:713**
    catch { try { Directory.Delete(settingsRoot, true); } catch { } }
ERR-8r | P3 | tests\NetCat.RealAppAcceptance\Program.cs:686**
    catch { if (!app.HasExited) { app.Kill(); await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); } }
ERR-8s | P3 | tests\NetCat.VmAcceptance\Program.cs:23 (и 29)**
    } catch { Console.WriteLine("InvalidEvidenceRequest"); return 2; }
ERR-8t | P3 | tests\NetCat.VmAcceptance\Program.cs:573**
    arguments = method.GetParameters().Length == 0 ? [[]] : [[RoutingMode.Global], [RoutingMode.Rules]];
ERR-8u | P3 | tests\NetCat.VmAcceptance\Program.cs:578**
    try {if(method.Invoke(instance,input) is Task task)await task.WaitAsync(TimeSpan.FromSeconds(90));}
ERR-8v | P3 | tests\NetCat.VmAcceptance\Program.cs:143**
    http.DefaultRequestHeaders.UserAgent.ParseAdd("NetCat/1.0.0-beta.1");
ERR-8w | P3 | tests\NetCat.ZapretParity\Program.cs:45-46**
    for(int i=0;i<100&&Process.GetProcessesByName("winws").Length==0;i++)await Task.Delay(100,ct);
ERR-8x | P3 | tests\NetCat.VmAcceptance\Program.cs:336 (ср. 333)**
    return conflictDetected ? 0 : 1;
ERR-8y | P3 | tests\NetCat.VmAcceptance\Program.cs:435-436**
    string bin = Path.Combine(AppContext.BaseDirectory, "..", "modules");

ERR-8b-a | P2 | TestSockets.cs:71-91, 113-118, 174-187 — «last resort»-блоки недостижимы на главном пути отказа
    catch (SocketException) when (i < 49)
ERR-8b-b | P2 | Candidate10Tests.cs:1148-1150 — root пятью .. + вакуумный assert
    var netcatRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
ERR-8b-c | P2 | Candidate32UiAuditTests.cs:34-62 — STA-раннер: исключение после SetResult глотается, мёртвый диспетчер вешает сюиту
    dispatcher.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher);
ERR-8b-d | P3 | RoutingTests.cs:337, 13-14; Candidate32ReleaseUiTests.cs:25-26; Candidate25Tests.cs:15; VerificationHarnessTests.cs:88 — шесть реализаций root с расходящейся диагностикой
    public static string FindRoot() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (d != null && !File.Exists(Path.Combine(d.FullName, "NetCat.sln"))) d = d.Parent; retur
ERR-8b-e | P3 | LifetimeTests.cs:42; Candidate32FinalAuditTests.cs:23-24; FinalCodeAuditTests.cs:27-28 vs Candidate19PreflightTests.cs:17 — две семантики пути к LifetimeProbe
    private static string Probe => Path.Combine(RoutingTests.FindRoot(),"tests","NetCat.LifetimeProbe","bin",new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name,"net8.0-windows","
ERR-8b-f | P3 | TestSockets.cs:37-57, 10-35 — SafePort щупает не тот эндпоинт; drain только у одного соседа; silent give-up
    int p = RandomNumberGenerator.GetInt32(49152, 65536);
ERR-8b-g | P3 | RoutingTests.cs:338-345 — TestArtifacts создаёт родителя, но не лист; GUID-каталоги не чистятся
    var dir = Path.Combine(FindRoot(), "artifacts", "test-logs");
ERR-8b-h | P3 | TestIsolation.cs:7,17; xunit.runner.json:3-4; Candidate18NativeCollection.cs:7; TrayInteractionTests.cs:14 — параллелизация выключена в четырёх местах, плюс рефлексия с !
    [assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
ERR-8b-i | P3 | TestIsolation.cs:16-17 + MainViewModel.cs:528,890-895 + MainWindow.xaml.cs:49 — IsSmoke=true глобален: UI-тесты исполняют другую конфигурацию
    // Unit fixtures must never start application monitors against the developer's VPN.
ERR-8b-j | P3 | Candidate32UiAuditTests.cs:9-18 — Dispose глотает ошибку удаления; один класс на 24 файла с non-UI тестами
    public sealed partial class Candidate32UiAuditTests : IDisposable
ERR-8b-k | P3 | Candidate32UiAuditTests.cs:131-142, 200; GlobalTorUiTests.cs:21-23, 38-50 — реальный тайминг как условие прохода
    for(
ERR-8b-l | P3 | VerificationModel.cs:279-288 (+ NetCat.VmAcceptance\Program.cs:23, 29) — Validate: catch { return false; }
    catch { return false; }
ERR-8b-m | P3 | VerificationModel.cs:37-42 vs 34-35 — мёртвый Tun() с расходящейся регистрозависимостью
    public static JsonObject Tun(string text, bool present) => new()
ERR-8b-n | P3 | RoutingTests.cs:169-177 — утверждение о живой сети внутри unit-класса
    var snapshot = PhysicalNetwork.Capture("");
ERR-8b-o | P3 | VerificationHarnessTests.cs:86-97 — реальный powershell.exe, PATH и 15 секунд
    var info=new System.Diagnostics.ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};

ERR-9a | P2 | UiResponsivenessMonitor.cs:23** (+ MainWindow.xaml.cs:63, MainViewModel.cs:251, SettingsStore.cs:375)
    Цитата: long start=Stopwatch.GetTimestamp();try{work();}finally{maximumAction=Math.Max(maximumAction,Stopwatch.GetElapsedTime(start).TotalMilliseconds);}
ERR-9b | P2 | MainWindow.xaml.cs:1168** (+ 1163-1176, 1161)
    Цитата: VM.FlushDesiredState();
ERR-9c | P2 | MainWindow.xaml.cs:1098** (+ MainWindow.xaml:39, 1190-1192)
    Цитата: if (!TrafficCanvas.IsVisible || TrafficCanvas.ActualWidth <= 0 || TrafficCanvas.ActualHeight <= 0) return;
ERR-9d | P2 | MainWindow.xaml.cs:1025** (+ 1031, 1055/1070/1074; ср. MainViewModel.cs:1096)
    Цитата: if (Interlocked.CompareExchange(ref journalActionRunning, 1, 0) != 0) return;
ERR-9e | P3 | MainWindow.xaml.cs:225** (+ 231, 243, 254; MainViewModel.cs:608; MainWindow.xaml:28)
    Цитата: VM.Busy = true;
ERR-9f | P3 | MainViewModel.cs:1086** (+ MainWindow.xaml.cs:66-67, 968; MainWindow.xaml:74, 78, 237, 54)
    Цитата: if (Busy) return; Busy = true; WorkCancellation.Dispose(); WorkCancellation = new();
ERR-9g | P3 | EditorDialog.cs:18** (+ MainWindow.xaml.cs:112-120, 115; EditorDialog.cs:14)
    Цитата: Accept.Click += async (_, _) => { try { Accept.IsEnabled = false; if (OnAccept == null || await OnAccept()) DialogResult = true; } catch (Exception e) { Error.Text = NetCat
ERR-9h | P3 | StateSmoke.cs:59** (+ 64)
    Цитата: if (!store.LoadDesiredState().TunEnabled && vm.DesiredState.TunEnabled) throw new Exception("Explicit TUN intent diverged from its own store.");
ERR-9i | P3 | StateSmoke.cs:44** (+ MainWindow.xaml:12)
    Цитата: var check=new CheckBox{DataContext=vm};check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,new Binding("State.Tun"){Mode=BindingMode.TwoWay})
ERR-9j | P3 | LiveRulesSmoke.cs:24** (+ 39, 21)
    Цитата: if(!config.Contains(expected) || absent!=null && config.Contains(absent)) throw new InvalidOperationException("Live rules were not applied: "+vm.Status);
ERR-9k | P3 | TransactionSmoke.cs:62** (+ 35)
    Цитата: GC.KeepAlive(view);
ERR-9l | P3 | Candidate32UiAuditTests.cs:190** (+ 203-205, 214-217, 47-50, 17)
    Цитата: public async Task JournalRetryAndStopClicksHaveExactlyOneTerminalResult()
ERR-9m | P3 | ScrollSmoke.cs:25-26** (+ SmoothScroll.cs:32)
    Цитата: var until=DateTime.UtcNow.AddSeconds(5); / while(Keyboard.Modifiers!=ModifierKeys.None && DateTime.UtcNow<until) await Task.Delay(50);
ERR-9n | P3 | MainWindow.xaml.cs:1214** (+ 1218, 1234, 1247-1253, 860-862)
    Цитата: if (VM.Strategies.Count > 2) { VM.Strategies[0].Passed = true; … }
ERR-9o | P3 | MainWindow.xaml.cs:357** (+ 363; SingBoxConfig.cs:192)
    Цитата: if (route.Length == 0 && RuleValidation.Domains(s.LocalDomains).Concat(PhysicalNetwork.Capture(s.PhysicalInterface).Suffixes).Concat(["local", "lan", "home.arpa"]).Any(Doma
ERR-9p | P3 | MainWindow.xaml.cs:40**
    Цитата: responsiveness=new(Dispatcher,metrics=>VM.WriteLog($"UI_METRICS samples={metrics.Samples} maxLatencyMs={metrics.MaximumLatencyMilliseconds:0.0} p95LatencyMs={metrics.P95Lat
ERR-9q | P3 | MainWindow.xaml.cs:861-862**
    Цитата: private void RoutingPage_Click(object sender,RoutedEventArgs e) => Pages.SelectedIndex=2; / private void ZapretPage_Click(object sender,RoutedEventArgs e) => Pages.Selected
ERR-9r | P3 | MainWindow.xaml.cs:1075-1079**
    Цитата: backgroundTicks++; / UpdateTraffic(); UpdatePingDisplay(); VM.PollRuntimeState();
ERR-9s | P3 | MainWindow.xaml.cs:49** (+ 59)
    Цитата: if (App.IsSmoke) return;
ERR-9t | P3 | MainWindow.xaml:175** (+ MainWindow.xaml.cs:711)
    Цитата: IsEnabled="{Binding Idle}" (кнопка «Обновить выбранные») — и внутри: if (VM.TestsBusy) throw new InvalidOperationException("Дождитесь завершения тестов или отмените их пере
ERR-9u | P3 | MainWindow.xaml.cs:326**
    Цитата: load.Click += (_, _) => { var f = new OpenFileDialog { Filter = "Списки|*.lst;*.txt|Все файлы|*.*" }; if (f.ShowDialog(d) == true) text.Text = File.ReadAllText(f.FileName);
ERR-9v | P3 | ColorPickerWindow.cs:47** (+ 63, 21)
    Цитата: swatches.Children.Add(new Border { Height = 40, CornerRadius = new(8), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(initial)), ToolTip = "Текущи
ERR-9w | P3 | FrontProxyEditor.cs:49** (+ 54, 67)
    Цитата: foreach (var control in new Control[] { Host, Port, Username, Password, ClearCredentials, ProcessPath, Check }) control.IsEnabled = enabled;
ERR-9y | P3 | MainWindow.xaml:54** (+ 220)
    Цитата: <TextBox Text="{Binding State.TestIntervalSeconds}" Width="65" Margin="8,0,16,0" …/> и <TextBox Text="{Binding State.FailureThreshold}" Width="50" …/>
ERR-9z | P3 | RuleEditor.cs:36** (+ tests-grep)
    Цитата: _ = NetCat.Engine.GeodataCache.Shared.Get(NetCat.Engine.Geodata.FilePath(window.VM.Bin, rule.Kind), rule.Kind == RuleKind.GeoIp).Match(rule.Value);

NET-1a | P2 | src\NetCat.Network\SubscriptionScheduler.cs:67-72**
    catch (Exception)
NET-1b | P2 | src\NetCat.UI\MainViewModel.cs:1526 + SubscriptionScheduler.cs:67-72**
    var revision = approvedRevision ?? ConfigRepository.Snapshot.Revision;
NET-1c | P2 | src\NetCat.Engine\ProfileIdentity.cs:34-45 + SubscriptionMerge.cs:178**
    return string.Join('|',profile.Host.ToLowerInvariant(),profile.Port,profile.Protocol,transport,path,security,sni,CredentialHash(config));
NET-1d | P3 | src\NetCat.Network\SubscriptionClient.cs:94, 121-124**
    ct = deadline.Token;
NET-1e | P3 | src\NetCat.Network\SubscriptionClient.cs:73-76**
    catch (SocketException)
NET-1f | P3 | src\NetCat.Network\SubscriptionClient.cs:173**
    var result = Encoding.UTF8.GetString(body.ToArray());
NET-1g | P3 | src\NetCat.Engine\SubscriptionMerge.cs:156-157**
    public static AppSettings Prepare(AppSettings current, Guid subscriptionId, IEnumerable<Profile> profiles, bool approveSecurityChanges = false, bool restoreExclusions = false) =>
NET-1h | P3 | src\NetCat.Engine\SubscriptionDocument.cs:106-107, 152**
    var allowed = new HashSet<string> { "name", "type", "server", "port", "uuid", "password", "cipher", "alterId", "udp", "tls", "servername", "sni", "skip-cert-verify", "client-finger
NET-1i | P3 | src\NetCat.Network\SubscriptionScheduler.cs:12-13, 17, 34**
    private readonly Dictionary<Guid, DateTimeOffset> attempts = [];
NET-1j | P3 | src\NetCat.Engine\ProfileImporter.cs:86**
    catch (Exception e) when (e is not OutOfMemoryException) { result.Errors.Add($"Строка {i + 1}: " + (e is NotSupportedException ? e.Message : "Некорректные параметры ссылки: " + e.G
NET-1k | P3 | src\NetCat.Core\ProfileSettingsMerge.cs:17**
    if(live==null)throw new OperationCanceledException("Профиль уже удалён другой операцией.");
NET-1l | P3 | src\NetCat.Network\Repositories.cs:28, 43-55**
    public AppSettings CurrentSettings => Snapshot.Read();
NET-1m | P3 | src\NetCat.Engine\SubscriptionMerge.cs:214**
    sub.LastRefreshSummary = outcome.Summary(document.ReceivedCount > 0 ? document.ReceivedCount : document.Profiles.Count + document.Errors.Count);
NET-1n | P3 | src\NetCat.Engine\ProfileImporter.cs:33, 274-275, 278, 352**
    if (Regex.IsMatch(input, @"(?m)^\s*(client|dev\s+(tun|tap))\s*$"))
NET-1o | P3 | src\NetCat.Engine\SubscriptionMerge.cs:3, 184**
    public sealed class SubscriptionSecurityApprovalRequiredException(int count) : IOException($"Подписка отключает проверку TLS-сертификатов в {count} профилях. Обновление не применен
NET-1p | P3 | src\NetCat.Network\SubscriptionClient.cs:8-24**
    public enum SubscriptionErrorKind

NET-2a | P2 | src/NetCat.Network/CorporateDnsGuard.cs:79, 180-196, 206-210 (+ TcpListenerRecovery.cs:18-28)**
    **Условия.** Конструктор запускает четыре цикла fire-and-forget и больше их никто не перезапускает:
NET-2b | P2 | src/NetCat.Network/PhysicalNetwork.cs:78, 87-91, 184 (+ RuntimeCoordinator.cs:559-562, RuntimePlanner.cs:43-52)**
    **Условия.** Whitelist типов адаптеров — только Ethernet/Wi-Fi:
NET-2c | P3 | src/NetCat.Network/NetworkRecovery.cs:278, 280-281, 64-65, 114-115 (+ RouterService.cs:847-848)**
    **Условия.** Один статический трекер на всех наблюдателей:
NET-2d | P3 | src/NetCat.Network/RouterService.cs:835-843, 865-868, 800-805**
    **Условия.** BlockUnavailableNetworkAsync вызывается ровно тогда, когда CaptureBinding бросил InvalidOperationException (адаптер переименован/отключён/без IPv4/без DNS), и использу

NET-3a | P2 | src/NetCat.Network/RuntimeCoordinator.cs:702-703, 470-473, 496-501; src/NetCat.Network/RouterService.cs:245-247; src/NetCat.Network/TorService.cs:100, 124-125
    Цитаты:
NET-3b | P3 | src/NetCat.Network/RouterService.cs:249; src/NetCat.UI/MainViewModel.cs:961-965
    Цитаты:
NET-3c | P3 | src/NetCat.Network/GuardedDirectGateway.cs:94, 122, 159, 220; src/NetCat.Network/LocalListener.cs:71, 92
    Цитаты:
NET-3d | P3 | src/NetCat.Network/RuntimeCoordinator.cs:341, 352-359, 368, 288-298
    Цитаты:
NET-3e | P3 | src/NetCat.Network/RuntimeCoordinator.cs:599-601, 658, 1346
    Цитаты:
NET-3f | P3 | src/NetCat.Network/RuntimeCoordinator.cs:1190-1195, 1204-1209, 1336, 1394; src/NetCat.Network/EffectiveRuntimeConfigBuilder.cs:56; src/NetCat.Core/RuntimeOrchestration.cs:276
    Цитаты:
NET-3g | P3 | src/NetCat.Network/SocketStartup.cs:37-49; ср. src/NetCat.Network/PortStartup.cs:35-42, 61, 71
    Цитаты:

NET-4a | P2 | src/NetCat.Network/OpenVpnRetryController.cs:40-45,47,149-153 + src/NetCat.Network/RuntimeCoordinator.cs:106,751-756
    Цитаты:
NET-4b | P2 | src/NetCat.Network/OpenVpnRetryController.cs:87-92,107-112,191 + src/NetCat.Network/RuntimeCoordinator.cs:1211-1212 (и :739-745)
    Цитаты (RecordSuccess — не сбрасывает manualAttempt):
NET-4c | P3 | src/NetCat.Network/OpenVpnSidecar.cs:150-151 vs :178,217
    Цитаты:
NET-4d | P3 | src/NetCat.Network/OpenVpnService.cs:262-265
    Цитата:
NET-4e | P3 | src/NetCat.Network/OpenVpnService.cs:292,294 + OpenVpnGenerationMonitor.cs:32
    Цитаты:
NET-4f | P3 | src/NetCat.Network/OpenVpnDestinationGateway.cs:21,77,214,223
    Цитаты:
NET-4g | P3 | src/NetCat.Network/OpenVpnGenerationMonitor.cs:70 + OpenVpnRetryController.cs:285-288
    Цитаты:

NET-5a | P2 | TorService.cs:21, 464-466, 898-902
    «Тор жив (Ready), но HTTPS-путь мёртв» — детектор есть (payload-проба каждые 30 с), реакции нет.
NET-5b | P2 | TorService.cs:56, 419-424, 524, 660-666
    В Auto-режиме суммарный лимит 6 минут может истечь раньше, чем каскад исчерпает все стадии — терминальная Error-защёлка без попытки Meek.
NET-5c | P3 | TorControlSession.cs:54, 80-81, 105
    TimeoutException("Tor command exceeded retry budget.") — недостижимый код; ошибка последней попытки никогда не маскируется, но и никогда не сообщается как «budget».
NET-5d | P3 | ManagedTorGateway.cs:27-31; TcpListenerRecovery.cs:18-21
    Accept-цикл front-гейтвея умирает окончательно на нетранзиентном SocketException; порт остаётся занятым, но соединения больше не принимаются.
NET-5e | P3 | TorConfiguration.cs:77-80, 93; TorService.cs:346
    pt_config.json — недоверенная схема: не-строковый элемент массива bridges даёт InvalidOperationException, который не покрыт ни одним catch-фильтром.
NET-5f | P3 | TorService.cs:446-451 (запрос), 400 (бюджет 8 с)
    Пока страна exit-узла неизвестна GeoIP, GETINFO ip-to-country отправляется каждую секунду polling-цикла в общем с основным GETINFO 8-секундном бюджете.
NET-5g | P3 | TorService.cs:102, 617-624; TorTransportCache.cs:30
    Ключ конфигурации не включает physical.Dns/DefaultRoute, а резолвер PT-хостов и сигнатура кэша транспорта — включают. Асимметрия при смене DNS на том же адаптере.
NET-5h | P3 | TorService.cs:537; MainViewModel.cs:940-949
    RetryAt публикуется в снапшоте Recovering, но не читается ни одним потребителем — время до ретрая пользователю не видно.
NET-5i | P3 | TorService.cs:386, 400; TorControlSession.cs:50-58
    8-секундный токен вызывающей стороны обнуляет retry-бюджет control-сессии для polling-команд.
NET-5j | P3 | TorUpdates.cs:14-15
    Два независимых Regex.Match по странице листинга: версия ядра и версия бандла могут разъехаться.

NET-6a | P2 | src/NetCat.Network/TelegramService.cs:33**
    > if (!System.Text.RegularExpressions.Regex.IsMatch(settings.TelegramWsSecret, "^[a-fA-F0-9]{32}$")) settings.TelegramWsSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(
NET-6b | P2 | src/NetCat.Network/ZapretService.cs:617-620**
    > if (globalCts.IsCancellationRequested && !ct.IsCancellationRequested)
NET-6c | P3 | src/NetCat.Network/ZapretService.cs:607-612**
    > else
NET-6d | P3 | src/NetCat.Network/ZapretService.cs:92**
    > Log?.Invoke($"ZAPRET_PROCESS state=exited pid={pid} exitCode={code} desired=on");
NET-6e | P3 | src/NetCat.Network/ZapretProbes.cs:97**
    > if(!json.RootElement.TryGetProperty("op",out var op) || op.GetInt32()!=10)throw new InvalidDataException("Gateway Hello не получен.");
NET-6f | P3 | src/NetCat.Network/SystemTrafficProbe.cs:83-85**
    > while(replies.Count < sent)
NET-6g | P3 | src/NetCat.Network/ConnectionLatency.cs:45**
    > return new(false, -1, "Ошибка соединения: AccessDenied");
NET-6h | P3 | src/NetCat.Network/FrontProxyProbe.cs:51-52**
    > using var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp);
NET-6i | P3 | src/NetCat.Network/SystemTunnelHealth.cs:70**
    > return await ConnectProbeAsync(IPAddress.Parse("172.29.255.1"),new IPEndPoint(IPAddress.Parse("1.1.1.1"),443),token);
NET-6j | P3 | src/NetCat.Network/SystemTunnelHealth.cs:64-66**
    > if (client == null || boundPort != sourcePort)
NET-6k | P3 | src/NetCat.Engine/Geodata.cs:72**
    > "domain_regex" => System.Text.RegularExpressions.Regex.IsMatch(value, n!.ToString(), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)),
NET-6l | P3 | src/NetCat.Engine/GeodataCache.cs:25**
    > if(entries.Count>=8) entries.Remove(entries.Keys.First());
NET-6m | P3 | src/NetCat.Network/TrafficMonitorService.cs:29-33**
    > var iface = NetworkInterface.GetAllNetworkInterfaces()
NET-6n | P3 | src/NetCat.Engine/ProcessHost.cs + SystemTrafficProbeWorker.cs:37-38**
    > var expected = SHA256.HashData(source);
NET-6o | P3 | src/NetCat.Network/TelegramService.cs:17**
    > public bool Ready => Running && connection != null;
NET-6p | P3 | src/NetCat.Network/ZapretService.cs:262**
    > if (line.Contains("windivert initialized. capture is started.", StringComparison.OrdinalIgnoreCase))
NET-6q | P3 | src/NetCat.Network/ZapretService.cs:395-398**
    > var identity = ProcessIdentity.CommandFingerprint(p);
NET-6r | P3 | src/NetCat.Network/ZapretService.cs:584**
    > statusCallback?.Invoke("Проверка не дала сетевых подтверждений: проверьте тестовый прокси и DNS.");

SEC-1a | P2 | src\NetCat.Core\SettingsStore.cs:366 | public virtual void SaveDesiredState(DesiredRuntimeState state) | Три файла состояния пишутся раздельно и без общей транзакции: settings.dpapi (SaveAsync — SettingsStore.cs:180, под gate), desired-state.json (SaveDesiredState — :366, под stateLock) и ui-state.json (SavePresentationState — :287, под stateLock); пути — SettingsStore.cs:32-35. Двухфазные записи видны у вызывающих: CommitFailoverAsync сначала сохраняет dpapi (MainViewModel.cs:1543-1549), затем desired-state (MainViewModel.cs:1550); аналогично MainViewModel.cs:251 и :1201 (await SaveAsync(); FlushDesiredState();). Падение между записями оставляет desired-state.json с устаревшим непустым SelectedVpnProfileId | При старте EffectiveRuntimeConfigBuilder.cs:17 отдаёт приоритет намерению: target.MainProfileId = desired.MainVpnEnabled ? desired.SelectedVpnProfileId ?? persisted.MainProfileId : null — восстановится старый профиль, победитель failover молча теряется; стартовая заплатка MainViewModel.cs:787-794 heals только случай SelectedVpnProfileId == null | Найти журнал/транзакцию, связывающую все три записи, или показать, что потребитель SelectedVpnProfileId сверяет его с MainProfileId при каждом старте (помимо null-случая)
SEC-1b | P2 | src\NetCat.Core\ProfileSecurity.cs:43 | pins.All(p => Regex.IsMatch(p, @"^(?:[a-fA-F0-9]{2}:){31}[a-fA-F0-9]{2}$")); | Regex требует ровно 32 пары (SHA256), а OpenVPN-директива peer-fingerprint принимает также SHA1 (20 пар) и форму с префиксом: peer-fingerprint name/name-prefix <fp>. Асимметрия видна в том же методе: verify-x509-name формы name/name-prefix учтена (ProfileSecurity.cs:40-41), peer-fingerprint — нет | Валидный .ovpn отклоняется при импорте: OpenVpnConfiguration.ValidateNewImport (ProfileImporter.cs:235-236) бросает «Новый профиль OpenVPN должен проверять сервер…» для конфига с SHA1-отпечатком или «peer-fingerprint name …»; тот же конфиг получает warning «старый профиль без проверки подлинности сервера» (ProfileSecurity.cs:47) | Показать, что OpenVPN на стороне NetCat не принимает SHA1/name-форму (или что Validate отбраковывает их раньше), либо что провайдеры не выдают эти формы
SEC-1c | P3 | src\NetCat.Core\SettingsStore.cs:61 | SettingsValidation.RepairSelections(settings); | Путь чтения настроек (ReadProtectedSettings → Load) выполняет только RepairSelections; полный SettingsValidation.Validate вызывается лишь на пути коммита (MainViewModel.cs:1488), а клампы TestTimeoutSeconds/FailureThreshold живут только в CommitDraftAsync (MainViewModel.cs:1454) — в самом Validate TestTimeoutSeconds не проверяется (сравните TestIntervalSeconds — SettingsValidation.cs:14). values ≤ 0 попадают в settings.dpapi из файла старой версии/повреждённого прогона | TestTimeoutSeconds ≤ 0 ломает health-наблюдение: VpnHealthMonitorService.cs:159 берёт его без клампа, ConnectionLatency.cs:18 — отрицательное → ArgumentOutOfRangeException из сеттера HttpClient.Timeout (вне try на :20), нулевое → deadline.CancelAfter(0) отменяется мгновенно (ConnectionLatency.cs:19) → проба каждый цикл падает в catch MonitorLoop (VpnHealthMonitorService.cs:126-129); те же значения уходят в RouterService.cs:690-691 и ZapretService.cs:465 | Показать, что TestTimeoutSeconds ≤ 0 не可达ен из dpapi (все писавшие версии клампили) или что потребители клампят сами
SEC-1d | P3 | src\NetCat.Core\AutostartService.cs:187 | d.Settings.ExecutionTimeLimit = "PT0S"; | COM-путь Write гарантирует PT0S и точную форму задачи, но при падении RegisterTaskDefinition (:210-215) включается fallback TrySchtasksCreate (:250-291), где ExecutionTimeLimit не выставляется вовсе (у schtasks-задачи дефолт 72 ч), а проверка IsMatch (:29-54) сравнивает только Exe/UserSid/Enabled/Highest/Interactive/Arguments — ни ExecutionTimeLimit, ни семантику UserId триггера /SC ONLOGON | Fallback либо не проходит verify (verified == null || !IsMatch → IOException :219-223 → откат SetAsync :67-71 — автозапуск «не включается», хотя задача создана), либо проходит с задачей, отличающейся от спеки: Task Scheduler убивает инстанс через 3 дня | Осмотреть XML задачи, созданной TrySchtasksCreate (settings/ExecutionTimeLimit и triggers/UserId), либо найти приёмочный тест, покрытия schtasks-fallback (Run-Candidate25-Autostart.ps1 / VmAcceptance)
SEC-1e | P3 | src\NetCat.Core\SettingsStore.cs:85 | var damaged = path + ".corrupt-" + | RestoreBackup при каждом восстановлении из .bak оставляет повреждённый оригинал как .corrupt-<UTC>-<guid> (SettingsStore.cs:85-93); аналогично LoadDesiredState — desiredPath + ".corrupt-" + guid (SettingsStore.cs:349). Ни там, ни там очистки нет (grep «corrupt» по src: единственныеConsumers — PackageStagingValidator.cs:71 (исключение стейджинга) и OpenVpnRouteJournal.cs:59 (один файл с фиксированным именем)) | Каталог %LOCALAPPDATA%\NetCat растёт на один файл за каждое событие повреждения; при циклическом повреждении (диск/антивирус) — неограниченное накопление мусора, который никто не читает | Найти очистку .corrupt-* в UpdateCleanup/App-старте или лимит их числа
SEC-1f | P3 | src\NetCat.Core\WindowsExecutableTrust.cs:82 | [DllImport("wintrust.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] private static extern bool CryptCATAdminAcquireContext2(out nint admin,nint subsystem,string algorithm,nint policy,uint flags); | CA5392 подтверждается: все 7 импортов wintrust.dll (:82-90) и advapi32/kernel32 (NetworkOwner.cs:12-14) без DefaultDllImportSearchPathsAssembly; при загрузке каталог приложения предшествует System32 | Если рядом с NetCat.exe окажется wintrust.dll/advapi32.dll/kernel32.dll того же имени (user-writable portable-каталог, ошибка деплоя), загрузится он, а не системный — проверка подписи powershell/msiexec/schtasks и создание мьютекса пойдут через чужой код; риск формален, т.к. каталог приложения и так корень доверия | Показать манифест деплоя, исключающий одноимённые DLL в каталоге приложения, либо добавить AssemblySearchPaths="SystemFirst"
SEC-1g | P3 | src\NetCat.Core\BufferedLog.cs:78 | line.Contains("10065", StringComparison.OrdinalIgnoreCase)) | Classify ищет «голые» коды ошибок подстрокой по строкам внешних бинарников (sing-box/zapret/tor stdout — недоверенный ввод): «10065» (:78), «10053» (:82), «10054» (:87) match в любом контексте — порты, байты, идентификаторы | Строка с числом 10065 (например, счётчик байт) попадает в категорию UnreachableHost и коалесцируется: Ingest (:158-203) скрывает её из UI (uiOutput=null) и тратит слот окна категории; в summary — «хост недоступен» вместо реального содержания | Показать, что боевые строки логов не содержат эти числа вне error-контекста (выборка diagnostic.log)
SEC-1h | P3 | src\NetCat.Core\NetworkOwner.cs:37 | using var mutex=new Mutex(); mutex.SafeWaitHandle=new SafeWaitHandle(handle,true); | Обёртка сырого хендла CreateMutexEx: если конструктор new Mutex() в .NET 8 создаёт хендл немедленно и сеттер SafeWaitHandle не закрывает прежний, безымянный хендл constructors- Mutex утекает на каждый экземпляр NetworkOwner (создаётся по разу на процесс — App.xaml.cs:54) | Утечка одного хендла на процесс — наблюдаемо только через object manager; CA2000-гигиена | Проверить исходник .NET 8 Mutex(): создаёт ли new Mutex() хендл сразу и закрывает ли сеттер SafeWaitHandle старый; если ленивое создание — ложнаяs
SEC-1i | P3 | src\NetCat.Core\NetworkLifecycleStateMachine.cs:20 | if (state == NetworkLifecycleState.Normal) | Публичный класс Core не имеет вызывающих в src (grep по всему дереву: только определение и tests — Beta1Tests.cs:309+, Candidate8Tests.cs:591, Candidate10Tests.cs:736); enum NetworkLifecycleState живёт через MainViewModel.cs:60-68 (выводится из ConvergencePhase). При этом state пишется неатомарно, а generation — Interlocked (:18-26, :28-35, :37-54): check-then-set без lock, Changed?.Invoke() вне синхронизации | Сейчас ничего не ломается (мёртвый код в проде); риск — тесты дают уверенность в машине состояний, которой нет в рантайме, а подключение к потокам монитора унаследует гонку (CompleteRebuild :39 проходит проверку generation, а Reset() успевает сменить state/generation до записи :43/:50) | Найти продакшн-вызывающий (DI/рефлексия) — grep его не нашёл; либо признать класс test-only и удалить
SEC-1j | P3 | src\NetCat.Core\ProfileSettingsMerge.cs:28 | result[result.IndexOf(live)]=System.Text.Json.JsonSerializer.Deserialize<Profile>(c,JsonSettings.Options)!; | Трёхсторонний merge сериализует live-профиль в JsonNode (c) и десериализует обратно, но Result/ResultDetails/TrafficResult/TrafficDetails помечены [JsonIgnore] (Models.cs:64,66,73,75) — в c их нет, после Deserialize Profile получает дефолт «Не проверен»/«Проверка ещё не выполнялась.» | Merge вызывается при любом изменении коллекции Profiles (MainViewModel.cs:1462, :1497 — подписочный refresh, failover-коммит): результаты тестов и трафика всех затронутых профилей обнуляются в UI до повторной проверки | Показать, что UI立即 перепроверяет профили после merge (результат восстанавливается), или что merge не вызывается для профилей с заполненным Result
    - **CA5392** — подтверждена, SEC-1f (WindowsExecutableTrust.cs:82-90; NetworkOwner.cs:12-14).

SEC-2a | P2 | src\NetCat.Engine\OwnedProcess.cs:86 (доп.: ProcessHost.cs:134,158,190-194,235)
    Цитата (OwnedProcess.cs:86):
SEC-2b | P2 | src\NetCat.Engine\ProfileImporter.cs:355 (доп.: 245-252, 278)
    Цитата (ProfileImporter.cs:355):
SEC-2c | P3 | src\NetCat.Engine\PackageStagingValidator.cs:162 (доп.: 59, 226, 84, 155)
    Цитата (PackageStagingValidator.cs:162):
SEC-2d | P3 | src\NetCat.Engine\ProfileIdentity.cs:36
    Цитата (ProfileIdentity.cs:36):
SEC-2e | P3 | src\NetCat.Engine\ProfileIdentity.cs:36
    Цитата (ProfileIdentity.cs:36): та же строка, что в SEC-2d — "openvpn|"+Hash(...)+"|"+profile.Username+"|"+profile.Password.
SEC-2f | P3 | src\NetCat.Engine\ProfileImporter.cs:141
    Цитата (ProfileImporter.cs:141):
SEC-2g | P3 | src\NetCat.Engine\SubscriptionDocument.cs:120
    Цитата (SubscriptionDocument.cs:120):
SEC-2h | P3 | src\NetCat.Engine\WinDivertDriverCleanup.cs:115
    Цитата (WinDivertDriverCleanup.cs:115):
SEC-2i | P3 | src\NetCat.Engine\RuntimeTrustReceipt.cs:65
    Цитата (RuntimeTrustReceipt.cs:65):

SEC-3a | P3 | src\NetCat.Updater\PublisherTrust.cs:21 |** var data=new TrustData { Size=(uint)Marshal.SizeOf<TrustData>(),Ui=2,Choice=1,File=ptr,Flags=0x1000 };
    **Условия:** поле Revocation структуры TrustData (PublisherTrust.cs:13) никогда не выставляется → 0 = WTD_REVOKE_NONE (WinTrust.h:107); в Flags=0x1000 нет ни одного бита WTD_REVOCA
SEC-3b | P3 | src\NetCat.Updater\PublisherTrust.cs:13 |** [StructLayout(LayoutKind.Sequential)] private struct TrustData { public uint Size;public nint Policy,Sip;public uint Ui,Revocation,Choice;public nint File;public uint StateAction;public nint State,Url;public uint Flags,Context; }
    **Условия:** struct обрывается на dwUIContext (Flags,Context), но WINTRUST_DATA содержит ещё pSignatureSettings (WinTrust.h:157-163, WIN8+): Marshal.SizeOf=80 против sizeof(WINTRUS
SEC-3c | P3 | src\NetCat.Updater\RecoveryChannel.cs:57 |** catch (ArgumentException) { }
    **Условия:** поиск родителя на строках 53-55 при «оригинал уже вышел» может дать InvalidOperationException и Win32Exception(6/87/1168) — родственный ApplyAuthenticatedJobAsync глот
SEC-3d | P3 | src\NetCat.Updater\PortableUpdate.cs:147-148 |** if (job.Smoke) return ["--smoke"]; / if (job.ResumeToken.Length == 0) return [];
    **Условия:** перезапуск после обновления/восстановления не наследует аргументы запуска исходного процесса: RestartArguments передаёт лишь smoke/resume-аргументы (PortableUpdate.cs:
SEC-3e | P3 | src\NetCat.Updater\StagedExecutableTrustPolicy.cs:57-63 |** var hashes = … .ToDictionary( path => Relative(root,path), HashFile, StringComparer.OrdinalIgnoreCase);
    **Условия:** payload sing-box получает wintun.dll через File.Copy (ModuleUpdater.cs:587-592), а в upstream-zip уже был файл, отличающийся лишь регистром (Wintun.dll): дедупликация 
SEC-3f | P3 | src\NetCat.Updater\ModuleUpdater.cs:892 |** var bytes=await client.GetByteArrayAsync($"https://raw.githubusercontent.com/Flowseal/tg-ws-proxy/{release.SourceTree}/{path}",ct);
    **Условия:** blob'ы Telegram качаются без лимита размера, тогда как все прочие загрузки ограничены (2 МБ/64 Б — SignedComponentUpdates.cs:34-35; 512 МБ — PackageLimits.cs:8); метр 
SEC-3g | P3 | src\NetCat.Updater\ZapretUpdatePreflight.cs:15 |** using var file = File.OpenRead(Path.Combine(candidate, "bin", "WinDivert.dll"));
    **Условия:** подготовленный payload zapret без bin\WinDivert.dll (смена раскладки upstream; наличие winws.exe/winws2.exe проверяется в ModuleUpdater.cs:554-561, а WinDivert.dll — н
SEC-3h | P3 | src\NetCat.Updater\SignedComponentUpdates.cs:88-89 |** "zapret" => File.Exists(Path.Combine(payload, "bin", "winws2.exe")) ? Path.Combine("bin", "winws2.exe") : File.Exists(Path.Combine(payload, "bin", "winws.exe")) ? Path.Combine("bin", "winws.exe") : "winws.exe", и "tg-ws-proxy" => "TgWsProxy_windows.exe",
    **Условия:** единственный вызов PrepareSignedComponentAsync отсечён release.Key is "sing-box" or "xray" or "tor" (ModuleUpdater.cs:507-510), а AuthorizeComponentAsync вызывается то
SEC-3i | P3 | src\NetCat.Updater\SignedComponentUpdates.cs:40-41 |** catch(HttpRequestException e)when(e.StatusCode==System.Net.HttpStatusCode.NotFound) / {Log?.Invoke($"UPDATE_CHECK module={upstream.Key} result=blocked reason=publisher-manifest-unavailable");return upstream;}
    **Условия:** манифест/подпись компонента для версии отдают 404 — метод возвращает unsigned upstream-релиз.
SEC-3j | P3 | src\NetCat.Updater\UpdateChannel.cs:16 |** private static string SecureRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat","updates");
    **Условия:** путь CommonApplicationData\NetCat\updates определён трижды: UpdateChannel.cs:16, UpdateCleanup.cs:7 и PortableUpdate.cs:61-62 (захардкожен); при этом UpdateChannel.Sta

SEC-4a | P2 | src\NetCat.UI\App.xaml.cs:56-60 | if(!await NetworkOwner.ShowExistingAsync()) MessageBox.Show("NetCat уже управляет сетью в другой Windows-сессии или от имени другого пользователя.","NetCat"); | Вторая инстанция B стартует, пока первая A ещё в процессе OnStartup: мьютекс Global\NetCat.NetworkOwner A захватывает на App.xaml.cs:54, а pipe SHOW/EXIT начинает слушать только на App.xaml.cs:226-232 — после DurableUpdate.Recover (:82), RecoverInterruptedInstalls (:87-90), OpenVpnService.RecoverAsync (:109), конструктора MainViewModel (:125) и создания трея (:186-218); ShowExistingAsync даёт один коннект с дедлайном 2 с (src\NetCat.Core\NetworkOwner.cs:184-187) | Запрос SHOW теряется: B показывает сообщение «уже управляет сетью в другой Windows-сессии или от имени другого пользователя» (неверное для той же сессии) и завершается; при hidden-autostart A окно не появляется вовсе. Тот же false-negative, когда pipe готов, но ShowMainWindow длится >2 с (дедлайн клиента 2 с против серверных 5 с, NetworkOwner.cs:109-114) | Опровергнуть: замерить на холодном старте интервал от захвата мьютекса (:54) до networkOwner.Listen (:226) — если стабильно <2 с и ShowMainWindow быстрее 2 с, гонка не проявляется; либо принять сообщение за设计上 допустимое
SEC-4b | P3 | src\NetCat.UI\App.xaml.cs:17-25 | if (e.Args is ["--release-driver", var moduleFolder]) | Аргументы приходят от скриптов (scripts\Remove-NetCatModules.ps1:51), хелпера апдейтера (src\NetCat.Updater\UpdateChannel.cs:41), schtasks (src\NetCat.Core\AutostartService.cs:23) и пользователя; паттерн is [...] требует точной арности. Лишний/пропущенный аргумент («--release-driver» без папки, «--apply-update job --smoke», опечатка в имени) — не ошибка, а тихий fall-through к полному UI-старту: в отличие от --probe-system-traffic, который отвергает неверный вызов кодом 2 (App.xaml.cs:29) | Вместо очистки драйвера/применения задания стартует полное приложение (NetworkOwner, трей, WinDivert-очистка при выходе); скрипт ждёт WaitForExit(15000) и падает с «Cleanup has not completed» (Remove-NetCatModules.ps1:53); задание апдейтера молча не применяется | Опровергнуть: показать, что все текущие вызовы дают ровно нужную арность и «полный старт на опечатке» — принятое поведение (тогда это только future-proofing-риск)
SEC-4c | P3 | src\NetCat.Core\NetworkOwner.cs:116-120 | else if (command[0] == 2 && exit != null)\n                    {\n                        await pipe.WriteAsync(\n                            new byte[] { 2 },\n                            deadline.Token); | Любой процесс того же пользователя запускает «NetCat.exe --exit» / «--stop» (App.xaml.cs:39-44); сервер EXIT пишет ack ДО запуска exit-колбэка (StopForExitAsync + Shutdown могут идти десятки секунд), клиент ExitExistingAsync читает ack и возвращает true (NetworkOwner.cs:199-200) | Код выхода 0 у «--exit» означает «запрос принят», а не «владелец остановился»: скрипт/вызывающий процесс, полагающийся на код 0 как на «_netcat_ остановлен_, можно удалять файлы», гонится с ещё живым владельцем (его WinDivert-драйвер, owner.json, секретные файлы runtime/ ещё на месте) | Опровергнуть: найти вызывающего «--exit»/«--stop», который трактует exit code как «остановлен» (сегодняgrep даёт только сам App); либо принять семантику ack-before-run за документированную
SEC-4d | P3 | src\NetCat.UI\JournalActionFeedback.cs:109-110 | for (var current = target; !string.Equals(current, root, StringComparison.OrdinalIgnoreCase); current = Path.GetDirectoryName(current) ?? throw new IOException("Недопустимый путь журнала."))\n            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("Ссылка в пути журнала заблокирована."); | Вызов OpenFolder(VM.Store.Root, VM.Store.Root) (src\NetCat.UI\MainWindow.xaml.cs:1008): для folder expected == root == target, поэтому цикл не исполняется ни разу — реparse-проверка не делается вообще (ни для target, ни для root); асимметрично с ветвью file, где сам diagnostic.log проверяется (:108) | Junction/симлинк на Store.Root (перенесённый LocalAppData) молча отдаётся Explorer'у: проверенный путь и открытый оболочкой могут быть разными каталогами (TOCTOU-алиасинг), причём единственный контроль, ради которого цикл написан, в folder-случае мёртв | Опровергнуть: показать, что Store.Root гарантированно не reparse (SettingsStore.cs:28-31 только CreateDirectory без проверки), либо что оболочка medium-IL открывает путь заново и расхождение безвредно
SEC-4e | P3 | src\NetCat.UI\DesktopIdentity.cs:22-23 | catch(IdentityNotMappedException){return "";}\n        catch(System.Security.SecurityException){return "";} | Warning() вызывается на каждом старте (App.xaml.cs:177); NTAccount(domain,user).Translate(:18) падает при недоступном контроллере домена/немапящемся SID — fail-open: возвращается "" и предупреждение не показывается, хотя сессионный пользователь (:10-11, WTSQuerySessionInformation) может отличаться от пользователя токена | Единожды намеренный сигнал «настройки и DPAPI-профили принадлежат другой учётной записи» (:20) молча исчезает именно в сценарии, где он важнее всего (доменная машина с недоступным DC) — пользователь не узнаёт о расхождении аккаунтов | Опровергнуть: показать, что развёртывание только локальные учётки (Translate не падает), либо что проглотить ошибку здесь безопаснее, чем показывать предупреждение о неизвестном пользователе
SEC-4f | P3 | src\NetCat.UI\TrayIntegration.cs:7 | public sealed class TrayIntegration : IDisposable | Класс не инстанцируется нигде в src и tests (grep: единственный пользователь — статический TrayIntegration.CreateMenu в MainWindow.xaml.cs:1247); живой трей — TrayIconService, и это вторая копия того же interop-слоя (структура NotifyIcon, Shell_NotifyIcon, дубликат CreateMenu) | Дрейф копий: TaskbarCreated-фильтр UIPI, retry-таймер и availabilityChanged есть только в TrayIconService (TrayIconService.cs:62, :123-128), тогда как «правильный» на вид TrayIntegration их не имеет — правка трея не в том файле молча теряет эффект; мёртвый код поддерживает вторую P/Invoke-поверхность | Опровергнуть: найти инстанцирование TrayIntegration (reflection, XAML, тесты) — grep по src и tests не дал ни одного; либо принять дубль за осознанную совместимость
SEC-4g | P3 | src\NetCat.UI\JournalActionFeedback.cs:78 | catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or COMException) | OpenTelegramProxy фильтрует Win32Exception наравне с остальными (:38 «... or System.ComponentModel.Win32Exception»), а Open — нет; Win32Exception возникает из Process.Start(UseShellExecute=true) (:94, ветка не-elevated) и из OpenUsingCurrentShell при выключенном UAC (ExplorerDesktopShell.cs:140-141, :162-163) | Асимметрия fallback'ов: при сломанной ассоциации файл/папка дают «сырое» исключение в статус без копирования пути в буфер обмена, тогда как tg://-ссылка в том же сценарии корректнопадает в FallbackCopied (:40-44) — два почти одинаковых catch-фильтра расходятся молча | Опровергнуть: показать недостижимость Win32Exception в Open приrequireAdministrator-манифесте (app.manifest) и включённом UAC — тогда расхождение теоретическое
SEC-4h | P3 | src\NetCat.UI\App.xaml.cs:249-250 | var destination = e.Args.FirstOrDefault(a => a.StartsWith("--snapshots="))?[12..];\n                if (destination != null) await window.CaptureScreensAsync(destination); | «--snapshots=» с пустым значением: срез [12..] даёт "" (не null), проверка «destination != null» проходит, CaptureScreensAsync("") падает на Directory.CreateDirectory("") (MainWindow.xaml.cs:1186); число 12 — магическая длина префикса, продублированная вручную | Smoke-прогон с пустым значением флага завершается исключением вместо понятной ошибки; переименование флага (--snapshotsX=) молча ломает срез — компилятор не свяжет 12 с именем | Опровергнуть: показать, что тесты всегда передают непустой путь, и пустое значение недостижимо; либо что Directory.CreateDirectory("") не бросает
SEC-4i | P3 | src\NetCat.UI\TrayIconService.cs:223 | [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NotifyIcon data); | Все P/Invoke пакета используют голые имена системных DLL без DefaultDllImportSearchPaths (TrayIconService.cs:210-227, TrayIntegration.cs:60-74, DesktopIdentity.cs:6-7, ProcessPickerWindow.xaml.cs:64-65, WindowFrame.cs:54-56, ExplorerDesktopShell.cs:749-790, JournalActionFeedback.cs:133-137, HeaderSmoke.cs:11); поиск загрузчика начинает с каталога приложения, а он в portable-установке перезаписываем (туда же апдейтер кладёт NetCat.exe — PortableUpdate.cs:331-332) | Подмена user32/shell32/advapi32/wtsapi32.dll файлом с тем же именем в каталоге установки перекрывает системную библиотеку: нативный вызов связывается не с System32; для elevated-процесса это граница доверия «кто может подменить» без хэш/подпись-проверки (в отличие от модулей через ModuleIntegrity) | Опровергнуть: показать, что установочный каталог всегда Program Files (не перезаписываем пользователем), или что в каталоге приложения никогда не оказывается одноимённых system-DLL
    - **P/Invoke-маршаллинг по существу**: структура NotifyIcon (TrayIconService.cs:212-222, TrayIntegration.cs:62-71) совпадает с NOTIFYICONDATAW (976 байт, выравнивание проверено); S

SEC-5a | P2 | src/NetCat.Network/LocalListener.cs:152-153 |**
    if (Marshal.ReadByte(row, 8) * 256 + Marshal.ReadByte(row, 9) == port)
SEC-5b | P3 | src/NetCat.Network/TelegramService.cs:38 |**
    PrivateFiles.ProtectDirectory(runtime,new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator));
SEC-5c | P3 | src/NetCat.Network/ZapretService.cs:395-398 |**
    var identity = ProcessIdentity.CommandFingerprint(p);
SEC-5d | P3 | src/NetCat.Network/ZapretProbes.cs:97 |**
    if(!json.RootElement.TryGetProperty("op",out var op) || op.GetInt32()!=10)throw new InvalidDataException("Gateway Hello не получен.");
SEC-5e | P3 | src/NetCat.Network/SystemTunnelHealth.cs:83 |**
    catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException)
SEC-5f | P3 | src/NetCat.Network/TorConfiguration.cs:77 |**
    var node=JsonNode.Parse(File.ReadAllText(path))?["bridges"]?[transportKey]?.AsArray();
SEC-5g | P3 | src/NetCat.Network/PhysicalNetwork.cs:99-104 |**
    (a.GetAddressBytes()[0] & 0xfe) != 0xfc) // not ULA (fc00::/7)
SEC-5h | P3 | src/NetCat.Network/RouteTable.cs:136-137 |**
    int count = Marshal.ReadInt32(table);
SEC-5i | P3 | src/NetCat.Network/RouterService.cs:860-866 |**
    var prior = JsonNode.Parse(await File.ReadAllTextAsync(active, ct))!;
SEC-5j | P3 | src/NetCat.Network/LocalListener.cs:161 |**
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);

SEC-6a | P2 | src\NetCat.ReleaseTool\Program.cs:86-91**
    foreach (var entry in zipArchive.Entries)
SEC-6b | P3 | src\NetCat.ReleaseTool\Program.cs:26**
    File.WriteAllText(Path.Combine(repo, "src/NetCat.Updater/ReleasePublicKey.hex"), Convert.ToHexString(key.GeneratePublicKey().GetEncoded()) + "\n");
SEC-6c | P3 | src\NetCat.ReleaseTool\Program.cs:12-16**
    var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
SEC-6d | P3 | src\NetCat.ReleaseTool\Program.cs:106-107**
    using var m = new FileStream(Path.Combine(output, "release-manifest.json"), FileMode.CreateNew); m.Write(bytes); m.Flush(true);
SEC-6e | P3 | src\NetCat.ReleaseTool\Program.cs:67-68**
    var trustedAllowlist = PackageStagingValidator.BuildTrustedAllowlist(folder);
SEC-6f | P3 | src\NetCat.ReleaseTool\Program.cs:13-14,20**
    var keyFile = Environment.GetEnvironmentVariable("NETCAT_RELEASE_KEY_FILE") ??
SEC-6g | P3 | src\NetCat.ReleaseTool\Program.cs:88-90** (асимметрия — :54)
    var entryPath = entry.FullName.Replace('\\', '/');

SEC-7a | P3 | src/NetCat.Network/OpenVpnDestinationGateway.cs:276 | «Drain().WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();» | Dispose вызывается при остановке gateway: accept-цикл ловит только OCE/SocketException/ObjectDisposedException (OpenVpnDestinationGateway.cs:83), TcpListenerRecovery ретраит лишь часть SocketError и пробрасывает остальное (TcpListenerRecovery.cs:18-21), HandleAsync — ещё более широкий, но не полный список (:116); если accept/request-задача упала或其他 типом или drain завис >15 с — GetResult бросает из Dispose; вызовы идут под локом (TorService.cs:589, :605) и с пути завершения UI (App.xaml.cs:294 → MainViewModel.cs:1814/1818) | Dispose бросает TimeoutException/исключение задачи внутри lock(stateGate): строки TorService.cs:590-591 (resources.Dispose, ready.TrySetCanceled) не выполняются,disposed=true уже выставлен (:586) — повторный Dispose не поможет, ресурсы утекают; на UI-пути — до 15 с заморозки | опровергнуть: подтвердить, что AcceptTcpClientAsync/HandleAsync не выпускают наружу IOException и прочие типы мимо фильтров :83/:116 и что на живой системе drain всегда завершается <15 с
SEC-7b | P3 | src/NetCat.Network/PortStartup.cs:142 | «public static bool IsCollision(string text) => text.Contains("address already in use",StringComparison.OrdinalIgnoreCase)» | семейство строковых классификаторов вывода внешних бинарников: OpenVpnGenerationMonitor.cs:79-80,101 («AUTH_FAILED»/«Exiting due to fatal error»/«Initialization Sequence Completed»), SubscriptionClient.cs:84 (подстроки «SSL»/«certificate»/«TLS»), TestFeedback.cs:8-15 (регистрозависимые Contains), WindowsExecutableTrust.cs:47 («O=Microsoft Corporation» точным сравнением после Split(',')), ModuleUpdater.cs:746 («wintun» в выводе --help) | при смене формулировок апстримом (обновление sing-box/openvpn/winws2/.NET) классификатор молча падает в ветку по умолчанию: PortCollisionException не возникает (RouterService.cs:804, OpenVpnSidecar.cs:253) — ретрай на занятом порту не срабатывает; метки ошибок деградируют | опровергнуть: тестами зафиксировать ожидаемые подстроки против фактического вывода тех версий бинарников, что кладутся в релиз, и показать стабильность формулировок между обновлениями модулей
SEC-7c | P3 | src/NetCat.Core/AutostartService.cs:283-285 | «var stderr = proc.StandardError.ReadToEnd();» / «var stdout = proc.StandardOutput.ReadToEnd();» / «proc.WaitForExit();» | fallback-ветка schtasks (когда COM RegisterTaskDefinition упал, :210-214): stdout и stderr перенаправлены (:262-263), читаются последовательно без таймаута; дедлок, если schtasks выведет >4 КБ в stdout, пока родитель читает stderr | TrySchtasksCreate зависает навсегда (WaitForExit без таймаута), задача автозапуска не создаётся и не сообщается об ошибке; фоновый тасет залипает, Busy остаётся true | опровергнуть: измерить фактический объём вывода schtasks.exe /Create /F /TN … (ожидается <<4 КБ) либо показать асинхронное чтение обоих потоков
SEC-7d | P3 | src/NetCat.Engine/PackageStagingValidator.cs:162 | «var isApprovedComponent = approved.Count == 0 || approved.Contains(relativePath);» | пустая коллекция — молчаливый сентинел «фильтра нет»: LoadApprovedComponents возвращает пустой HashSet, если ресурс NetCat.PackageComponentAllowlist отсутствует/пуст И все четыре probe-пути не найдены (:41-59); вshipped-сборке ресурс есть (NetCat.Engine.csproj:1) | проверка «одобренный инвентарь» тихо отключается — в пакет проходит любой файл с допустимым расширением (.exe/.txt/…), без предупреждения; остаётся только allowlist расширений и explicitAllowlist манифеста (:169) | опровергнуть: тест на пустой/битый ресурс (Validate должен бросать или шуметь, а не пропускать) либо подтверждение, что ReleaseTool никогда не запускается без ресурса и probe-файлов
    | Кандидат | file:line | Причина опровержения |

UPD-1a | P2 | src\NetCat.Updater\PortableUpdate.cs:204-205, 384-385**
    Цитата:
UPD-1b | P2 | src\NetCat.Updater\UpdateJournal.cs:63-64; src\NetCat.Updater\PortableUpdate.cs:389-390**
    Цитата:
UPD-1c | P2 | src\NetCat.Updater\UpdateJournal.cs:99**
    Цитата:
UPD-1d | P2 | src\NetCat.Updater\ModuleUpdater.cs:1295-1303; src\NetCat.Updater\ComponentInstallJournal.cs:63**
    Цитата:
UPD-1e | P2 | src\NetCat.UI\App.xaml.cs:76-81; src\NetCat.Updater\UpdateChannel.cs:39; src\NetCat.Updater\UpdateJournal.cs:112-114**
    Цитата:
UPD-1f | P3 | src\NetCat.Updater\UpdateJournal.cs:154-158**
    Цитата:
UPD-1g | P3 | src\NetCat.Updater\ModuleUpdater.cs:1223**
    Цитата:
UPD-1h | P3 | src\NetCat.Updater\ModuleUpdater.cs:703-707 (ср. 1158)**
    Цитата:
UPD-1i | P3 | src\NetCat.Updater\UpdateJournal.cs:44-45**
    Цитата:
UPD-1j | P3 | src\NetCat.Updater\UpdateJournal.cs:85-92**
    Цитата:
UPD-1k | P3 | src\NetCat.Updater\PortableUpdate.cs:286-291 (и 317-321)**
    Цитата:
UPD-1l | P3 | src\NetCat.Updater\UpdateJournal.cs:159-161**
    Цитата:

UPD-2a | P1 | scripts\Build-Test.ps1:15; scripts\Build-Release.ps1:13; scripts\Sign-Release.ps1:8; src\NetCat.Updater\PublisherTrust.cs:26-29; src\NetCat.Updater\PortableUpdate.cs:60**
    > dotnet publish src/NetCat.UI/NetCat.UI.csproj -c Release -r win-x64 --self-contained true -o $taskOutput -p:CandidateName=$candidateName -p:DebugType=None -p:DebugSymbols=false -
UPD-2b | P2 | src\NetCat.ReleaseTool\Program.cs:12,26 (ср. 15-16,19)**
    > var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..")); (Program.cs:12)
UPD-2c | P2 | scripts\Build-Test.ps1:6-8; scripts\Write-PackageManifest.ps1:38; src\NetCat.Updater\PortableUpdate.cs:38,42; scripts\Pack-Portable.ps1:129**
    > if (-not (Test-Path -LiteralPath 'bin/modules.lock.json')) { throw 'Run scripts/Fetch-OfficialModules.ps1 first' } … (Build-Test.ps1:6-8 — три pre-check, tor среди них нет)
UPD-2d | P2 | scripts\Fetch-TelegramHeadless.ps1:38; src\NetCat.Engine\PackageComponentAllowlist.json:102-115,140-145,408-420; scripts\Pack-Portable.ps1:82-86; scripts\Write-PackageManifest.ps1:28**
    > python -m pip download --index-url https://pypi.org/simple --only-binary=:all: --platform win_amd64 --python-version 313 --dest $taskWheels 'cryptography==46.0.5' certifi (Fetch-
UPD-2e | P2 | scripts\Build-Release.ps1:7-10; scripts\Build-Test.ps1:12; листинг artifacts\**
    > $taskFolder=Join-Path $taskRoot "artifacts/NetCat-$Version" / $taskAssets=Join-Path $taskRoot "artifacts/release-$Version" / if((Test-Path -LiteralPath $taskFolder) -or (Test-Pat
UPD-2f | P3 | scripts\Pack-Candidate25-Release.ps1:7-8,13,17-27; scripts\Build-Test.ps1:15,21; scripts\verification\Measurements.ps1:2; scripts\verification\Invoke-GuestStage.ps1:15**
    > if (Test-Path -LiteralPath $taskDestination) { Remove-Item -LiteralPath $taskDestination -Recurse -Force } (Pack-Candidate25-Release.ps1:7-8)
UPD-2g | P3 | scripts\Test-Candidate25Evidence.ps1:7; scripts\Test-ZapretLifetime.ps1:15; scripts\Run-Candidate25-FullSystemAcceptance.ps1:101-104; scripts\Run-Candidate24-FullAcceptance.ps1:27,31**
    > $Runner = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\NetCat.VmAcceptance\bin\Debug\net8.0-windows\NetCat.VmAcceptance.exe')) (Test-Candidate25Evidence.ps1:7)
UPD-2h | P3 | global.json:1-7; .review\coverage.md:4; scripts\Pack-Candidate25-SourceSnapshot.ps1:26**
    > "version": "8.0.425", "rollForward": "latestPatch", "allowPrerelease": false (global.json:3-5)
UPD-2i | P3 | src\NetCat.Updater\SignedComponentUpdates.cs:15,40-41; src\NetCat.Updater\ModuleUpdater.cs:103-104; src\NetCat.ReleaseTool\Program.cs:35,37**
    > return $"https://github.com/akapustyanik/NetCat/releases/download/modules-{key}-{version}/"; (SignedComponentUpdates.cs:15)
UPD-2j | P3 | NetCat.sln:8-23; scripts\Build-Test.ps1:10; scripts\Pack-Portable.ps1:128**
    > dotnet test NetCat.sln -c Release -warnaserror @taskTestFilter --logger "trx;LogFileName=$BuildName.trx" --results-directory "artifacts/$BuildName-test-results" (Build-Test.ps1:1
UPD-2k | P3 | scripts\Test-ZapretLifetime.ps1:26-28**
    > Wait-Check { (Test-Path -LiteralPath $taskFile) -or $taskOwner.HasExited } / if($taskOwner.HasExited) {throw $taskError.Result} / $taskChildId=[int]((Get-Content -Raw -LiteralPat
UPD-2l | P3 | scripts\Remove-NetCatModules.ps1:44-46**
    > if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne '167454D556EADE28134733A1BB2599F2D4BF8978') {throw 'The cleanup executable must have a valid tru
UPD-2m | P3 | scripts\Build-Test.ps1:42; src\NetCat.Updater\ModuleUpdater.cs:388**
    > $taskArchiveName=if($candidateName -ne 'Release'){"$BuildName.zip"}else{"NetCat-v$taskVersion.zip"} (Build-Test.ps1:42)

UPD-3a | P2 | MainViewModel.cs:1978 + UpdateProgress.cs:10
    public bool UpdateActive=>update!=null&&update.Phase is not (UpdateProgressPhase.Completed or UpdateProgressPhase.Failed or UpdateProgressPhase.Cancelled);
UPD-3b | P2 | PortableUpdate.cs:317-321 (нет читателя)
    await TryWriteUpdateStatusAsync(
UPD-3c | P2 | MainWindow.xaml.cs:1165 + MainViewModel.cs:1202,1835
    public async Task ExitAsync()
UPD-3d | P2 | MainWindow.xaml.cs:716 vs MainViewModel.cs:879-880
    return await PortableUpdate.PrepareAsync(release, AppContext.BaseDirectory, VM.State.PinnedModules, token,
UPD-3e | P3 | MainViewModel.cs:1142-1147 + 2033-2034
    Modules.Clear();
UPD-3f | P3 | RecoveryChannel.cs:27-28, 66
    var job = new UpdateJob(root, "", Environment.ProcessId, Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks,
UPD-3g | P3 | MainWindow.xaml.cs:68 + ApplicationUpdateHandoff.cs:36-39
    private void Cancel_Click(object sender, RoutedEventArgs e) => VM.CancelCurrentOperation();

UPD-4a | P1 | Deploy-Candidate26.ps1:29 (+ Test-Candidate26-Startup.ps1:26, Deploy-Candidate28.ps1:15)**
    Цитата: Copy-Item -LiteralPath $c26Exe -Destination 'C:\NetCat-C26-acceptance\work\NetCat.exe' -ToSession $s -Force — при этом в единственном Deploy из трёх нет шага остановки проц
UPD-4b | P2 | Run-Candidate30-Acceptance.ps1:30, 34**
    Цитата: & powershell.exe -ExecutionPolicy Bypass -File $scriptPath … $summary += [ordered]@{ Script = $script / Status = "SUCCESS".
UPD-4c | P2 | Run-Candidate25-Autostart.ps1:43, 46 (+ Measurements.ps1:2)**
    Цитата: if($observed.Boot -ne $before.Boot -and $observed.TunHealthy -and $observed.OpenVpnReady){break} … if(-not $observed){throw 'VM unreachable; autostart NOT VERIFIED. Restore
UPD-4d | P2 | Run-TorRealApp.ps1:54, 99, 126, 136**
    Цитата: $output=Join-Path 'C:\ProgramData\NetCat-Audit-Private' ('launcher-'+$run) … PrivateEvidence="C:\ProgramData\NetCat-Audit-Private\real-app-$run" … $guestJsonPath = "$($resu
UPD-4e | P2 | Run-TorRealApp.ps1:41, 105, 107**
    Цитата: if(@(Get-Process NetCat,testhost,tor,lyrebird,sing-box,xray,openvpn,winws -ErrorAction SilentlyContinue).Count){throw 'VM has active runtime/tests.'} … $process=Start-Proce
UPD-4f | P2 | Run-NovemberVmTargeted.ps1:27-28, 52-53**
    Цитата: $exists=Invoke-Command -Session $session -ScriptBlock {param($folder)Test-Path -LiteralPath $folder} -ArgumentList $guestOutput / if(-not $exists) … foreach ($name in 'NetC
UPD-4g | P2 | Run-Candidate25-FullSystemAcceptance.ps1:415**
    Цитата: $site=Get-SiteAStatus ((Get-Content -LiteralPath 'C:\NetCat-C25-acceptance\site-a.txt' -Raw).Trim()).
UPD-4h | P2 | Run-Candidate24-FullAcceptance.ps1:69 (+ Run-Candidate25-FullSystemAcceptance.ps1:202, 227, 241, 276, 302)**
    Цитата: $process.WaitForExit() (C24:69); $p.WaitForExit() (C25FS:202 и далее).
UPD-4i | P2 | Test-Candidate26-Startup.ps1:61 (+ src\NetCat.Network\OpenVpnService.cs:356)**
    Цитата: $journalFile = Join-Path $runtime 'openvpn-route-journal.json' — источник пишет: routeJournal = Path.Combine(runtime, "openvpn-route.json");.
UPD-4j | P2 | Test-OpenVpnStandaloneProbe.ps1:24-29, 127-129**
    Цитата: $proc = Start-Process -FilePath $openvpnExe -ArgumentList @(…'--dev-node', 'NetCat-OpenVPN'…) -RedirectStandardOutput $ovpnLog … … # Cleanup / try { Remove-NetRoute … } cat
UPD-4k | P2 | Test-EnableOpenVpn.ps1:7-8**
    Цитата: $p = Start-Process -FilePath $runner -ArgumentList 'C:\NetCat-C26-acceptance\evidence', '--enable-openvpn' -NoNewWindow -Wait -PassThru … / Write-Host "ExitCode: $($p.ExitC
UPD-4l | P2 | Test-Vm11Connection.ps1:19-21**
    Цитата: if (Wait-Job $job -Timeout 15) { / $info = Receive-Job $job / Remove-Job $job -Force / $info | Format-List.
UPD-4m | P2 | Test-Candidate25Evidence.ps1:7 / Test-ZapretLifetime.ps1:15 / Deploy-HelperToVm11.ps1:3 / Run-TorRealApp.ps1:12 / Run-NovemberVmTargeted.ps1:7**
    Цитата: $Runner = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\NetCat.VmAcceptance\bin\Debug\net8.0-windows\NetCat.VmAcceptance.exe')) (Debug) против $helper = Join-Pa
UPD-4n | P2 | Deploy-Candidate30.ps1:60, 67 / Deploy-Candidate26.ps1:44 / Deploy-Runner.ps1:10-12**
    Цитата: RunnerExists = Test-Path -LiteralPath 'C:\NetCat-C30-acceptance\work\runner\NetCat.VmAcceptance.exe' … if ($guestResult.GuestHash -ne $expectedHash) { throw … … ModulesCoun
UPD-4o | P2 | Run-Candidate24-FullAcceptance.ps1:21, 77, 346, 379**
    Цитата: Remove-Item -Path C:\NetCat-C24-acceptance -Recurse -Force -ErrorAction SilentlyContinue … ExitCode = $process.ExitCode (пишется, не бросается) … Status = if ($hashMatches 
UPD-4p | P2 | Test-Candidate26-Startup.ps1:83-85**
    Цитата: $evidenceDir = Join-Path $repoRoot 'artifacts\Candidate26-acceptance-evidence' / $resPath = Join-Path $evidenceDir 'startup-test-a.json' / $res | ConvertTo-Json -Depth 6 | 
UPD-4q | P2 | Test-Candidate26-Startup.ps1:39, 66, 68**
    Цитата: $ovpnReady = (Test-OpenVpnReady $text $inv) -and ($ovpn.Count -eq 1) … Ready = $ready … OpenVpnReady = $ready.
UPD-4r | P2 | Run-PreFlight.ps1:17 (+ Test-Candidate26-Startup.ps1:19, Test-OpenVpnStandaloneProbe.ps1:14)**
    Цитата: Get-Process -Name NetCat, sing-box, openvpn, xray, zapret -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue.
UPD-4s | P3 | Run-NovemberVmSmoke.ps1:36 (сравнение: Run-BuiltinTorPackageSmoke.ps1:71)**
    Цитата: if($result.ExitCode -ne 0 -or $result.RemainingOwnedRuntimeCount -ne 0){throw 'Guest EXE smoke did not pass.'} против if($result.ExitCode -ne 0 -or $result.StderrBytes -ne 
UPD-4t | P3 | Deploy-HelperToVm11.ps1:9-18, 20-24**
    Цитата: Write-Host "Cleaning remote helper directory..." … Get-ChildItem -LiteralPath $path -File | Remove-Item -Force … Write-Host "Copying fresh helper files..." … Get-ChildItem 
UPD-4u | P3 | Run-BuiltinTorPackageSmoke.ps1:14, 62-69 (+ Run-GlobalTorPackageSmoke.ps1:67)**
    Цитата: $guestReviewName='builtin-review-'+(Get-Date -Format 'yyyyMMdd-HHmmss') … Copy-Item -LiteralPath "$guestRoot\baseline\artifacts\update-progress-ui.png" -Destination "$evide
UPD-4v | P3 | Run-Candidate25-FullSystemAcceptance.ps1:390, 448-460, 566-568**
    Цитата: Remove-PSSession $session -ErrorAction SilentlyContinue … $s1 = Connect-VmSession / $rebootEvidence += Get-VmRebootMetrics $s1 "All_Components_OFF" $r1 / Remove-PSSession $
UPD-4w | P3 | Test-ZapretLifetime.ps1:6-8, 39**
    Цитата: $taskRun=Join-Path $taskLogs ('zapret-live-'+[guid]::NewGuid().ToString('N')) … $taskReport=Join-Path $taskLogs 'zapret-live-report.json' … $taskChild.CommandLine -notmatch
UPD-4x | P3 | Run-Candidate25-Autostart.ps1:46, 51-53**
    Цитата: if(-not $observed){throw 'VM unreachable; autostart NOT VERIFIED. …'} … if($prepared){ / if(-not $session){$session=New-PSSession -VMName $VmName -Credential $credential}.
UPD-4y | P3 | Test-Candidate26-DefaultRoute.ps1:85-87, 100**
    Цитата: } } catch { $restoreFailure=$true } finally { / Set-NetIPInterface -AddressFamily IPv4 -InterfaceIndex $PhysicalInterfaceIndex -InterfaceMetric $original.InterfaceMetric -A
UPD-4z | P3 | Run-NovemberVmTargeted.ps1:75-76, 84-85**
    Цитата: & taskkill.exe /PID $process.Id /T /F | Out-Null / throw 'The bounded VM test run exceeded its deadline.' … foreach ($name in "$Run.trx","$Run.stdout.txt") { Copy-Item -Fro

