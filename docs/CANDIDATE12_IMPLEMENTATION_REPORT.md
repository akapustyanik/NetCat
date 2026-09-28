# NetCat 1.0.0-beta.1 Candidate12 — Astra

## Результат и ограничения

Candidate12 собран в `artifacts/NetCat-1.0.0-beta.1-Candidate12/`. Это непубликованный кандидат для проверки. Работающий пользовательский VPN, маршруты Windows и пользовательские процессы winws не отключались и не перенастраивались. Перезагрузка, реальный отказ VPN-сервера, физическое отключение сети и sleep/resume остаются ручной приёмкой.

Исходная production-сборка компилировалась, а Candidate12Tests имел 33 ошибки компиляции. Сохранены входящие исходники и SHA256. Candidate11 EXE (SHA256 5DC47DFD9DCAC6438080BAE7CB411C216CD45BB79C6AC58A5427680D6DD91E87) и его исторический TRX 419/419 не изменены. Отдельный Candidate11 source snapshot не найден; точное сравнение с ним не заявляется. Решения KEEP/REWORK/DROP, граф вызовов и девять последовательных обзоров — в CANDIDATE12_AUDIT.md.

## Изменения

- Смена A→B: отдельный snapshot, preflight, защита от устаревшего выбора, сохранение, explicit desired selection, reconcile. Router получает B; проверены A→B→A, отказ preflight и диска, отсутствие окна и заблокированный Dispatcher. Удалён дублирующий Router.SwitchProfileAsync.
- Репозиторий использует copy-on-write и атомарную запись. Неизменяемое событие с номером ревизии проецируется на создающий Dispatcher. Ошибка UI не прерывает сохранение и reconciliation. Координатор читает репозиторий, а не UI-копию committed.
- UI-команды больше не вызывают Router.Apply/Set/Stop/Refresh и Zapret.Apply/Stop напрямую. Удалены generic apply/rollback/stop callbacks. Тесты Zapret и orderly shutdown сериализованы координатором. Desired ON сохраняется при завершении приложения.
- Effective config строится из свежих данных. Новая стратегия Zapret больше не заменяется уже работающей. Фингерпринт учитывает стратегию, аргументы, используемые файлы, домены сценария и индекс физического адаптера.
- TUN: выход процесса — сильный сигнал; одновременное отсутствие интерфейса и маршрутов требует повторного подтверждения. Ошибка локального SOCKS probe остаётся слабым сигналом, ошибка чтения маршрутов — Unknown. HTTP-ошибки upstream не становятся структурным отказом TUN.
- PhysicalNetworkMonitor живёт вместе с приложением: NetworkChange вызывает немедленное наблюдение, 60 секунд — резервная проверка. App также сообщает о Resume. Никаких Busy/TestsBusy/MainWindow gates. Новая сеть проверяется повторно перед объявлением convergence.
- UI показывает Waiting/Reconciling/Degraded/Converged из координатора. Убраны конкурирующий UI-watchdog и таймер, скрывающий зависшее сообщение.
- OpenVPN learned routes валидируются и сохраняются без UI. Совмещённое изменение профиля/маршрутов вызывает одно изменение ядра. Отдельное изменение overlay применяется даже при прежнем физическом интерфейсе. Это реальный stop/start ядра, не hot reload. Missing routes восстанавливаются без reconnect; Unknown/Error остаётся pending. Ошибка Stop блокирует последующую очистку и повторяется, даже если сам процесс уже завершился.
- Zapret ready требует полного сообщения WinDivert о старте capture. Проверены отсутствие сообщения, ранний exit и cancellation. Владение требует точных PID/start ticks/session/path/command SHA256/owner metadata; перед kill открытый процесс проверяется повторно. Неизвестные данные не разрешают завершать процесс.
- VpnHealthMonitor и TrafficMonitor работают без окна. Health guard атомарный, failover выбирает только проверенного кандидата и запрашивает reconcile. Traffic использует физический InterfaceIndex и монотонное время, сбрасывает baseline после смены адаптера, rollback счётчика и сна.
- Старые тесты адаптированы к явной fake route observation, асинхронной смене выбора и одному обновлению ядра. В production не добавлены speculative API aliases.

## Доказательства

Чистая сборка всей solution: 0 ошибок, 0 предупреждений.

Свежая discovery после всех правок: **464**.
Финальный полный прогон: **464 выполнено, 464 успешно, 0 ошибок, 0 пропусков**.
Candidate12: **45** случаев; WPF/Dispatcher внутри Candidate12: **3**; traffic во всём наборе: **11**; composition: **8**.

Файлы:
- `artifacts/Candidate12-verification/discovery.txt`
- `artifacts/Candidate12-verification/discovered-tests.json`
- `artifacts/Candidate12-verification/Candidate12-final.trx`
- `artifacts/Candidate12-verification/test-summary.json`
- `artifacts/Candidate12-verification/tested-source-sha256.json`

Composition использует настоящий builder/planner/coordinator/repository и fake runtime, physical, TUN, clock. Последовательность:
1. StartZapret → StartMainRouter → WaitTunReady.
2. A→B: EnsureMainRouterForProfileChange → WaitTunReady.
3. Новая стратегия: только StartZapret.
4. Слабый TUN probe: никаких runtime действий.
5. Потеря физической сети: WaitForPhysicalNetwork; desired сохранён.
6. Возврат с новым индексом: StartZapret → EnsureMainRouterForPhysicalBinding → WaitTunReady.
7. Смерть Zapret: только StartZapret.
8. OpenVPN: StartOpenVpn → FinalizeRouting; learned route сохранён до overlay.
9. Headless upstream failover; следующий проход пустой, состояние Converged.

Отдельный тест с управляемыми часами подтверждает backoff и повтор очистки после завершения процесса.

## Проверка точного EXE

FileVersion: **1.0.0.1**.
ProductVersion: **1.0.0-beta.1**.
NetCat.exe SHA256: **6089D83B45D2117B87D8C46787DEEF6FA70AD030AE9ED6156F59A52A999EB4BF**.

Именно этот EXE запущен с `--smoke` в RunAsInvoker, exit code **0**, SHA256 до/после одинаков. Smoke использует отдельный SettingsStore и loopback-only native cores; при проверке генерируемого TUN config его настоящий inbound удаляется в тестовом адаптере. Реальный TUN/WinDivert пользователя не затрагивается.

Smoke:
- native header drag и все 7 вкладок на ширинах 1120/820;
- плавная прокрутка Zapret и колёсико поверх модулей;
- живое add/edit/reorder/remove правил на настоящем sing-box без TUN;
- переключение YouTube/Telegram маршрутов в генерируемой конфигурации;
- WPF configuration/selection/persistence и ошибки сохранения;
- 10 000 строк лога: UI input обработан за 539 мс, UI удерживает ограниченное число строк;
- снимки всех вкладок, светлой и тёмной темы, tray, process picker и редакторов.

Результаты и PNG находятся в `artifacts/Candidate12-verification/smoke/`.

## Review ZIP

`artifacts/NetCat-1.0.0-beta.1-Candidate12-review.zip` содержит:
- текущие исходники и scripts;
- полный portable artifact с modules и NetCat.exe;
- данный отчёт и forensic audit;
- свежие discovery/TRX/build/smoke evidence;
- точный diff относительно сохранённого входящего Candidate12 worktree.

Приватные ключи подписи, пользовательские настройки, профили и runtime секреты не включаются. SHA256 review ZIP записывается после закрытия архива в соседний `.sha256`; итоговая проверка ZIP и EXE внутри — в `Candidate12-verification/archive-verification.json`.

## Ручная приёмка всё ещё нужна

A. При включённом VPN выбрать B вместо A, затем вернуться на A. Ожидается: нет CollectionView exception, desired VPN остаётся ON, одно семантическое изменение Router на каждый выбор, активный профиль соответствует выбору, ручное OFF/ON не нужно.

B. Обычная работа несколько минут. Единичный слабый health probe не должен перезапускать Router; восстановление TUN допускается только при подтверждённом структурном отказе.

C. Отключить все физические подключения к интернету, подождать и вернуть сеть. Ожидается устойчивый WaitingForPhysicalNetwork без спама ошибок, немедленное восстановление по событию сети, выход UI из rebuilding и автоматический возврат Zapret при desired ON.

D. Включить VPN/TUN/Zapret, автозапуск и HiddenToTray, перезагрузить ПК. Не открывать NetCat минимум 60 секунд. Компоненты и health monitoring должны восстановиться без окна.

E. Включить свой OpenVPN. Ожидается: нет WPF exception, learned routes сохранены, маршруты подтверждены, одно семантическое обновление маршрутизации. Затем проверить остановку и очистку маршрутов.

F. Заблокировать фактический текущий VPN endpoint через Windows Firewall. Ожидается: обнаружение отказа фоновым health monitor, отсутствие цикла структурного перезапуска TUN, failover при включённой автосмене и компактный журнал инцидента. После проверки убрать созданное тестовое правило firewall.

G. Усыпить ПК и возобновить работу. Проверить восстановление компонентов и трафика без регрессии.

Эти проверки намеренно не выполнялись на текущем подключении, через которое идёт работа с вами.

**NOT PUBLISHED** — ни тег, ни GitHub release, ни PR не созданы.
