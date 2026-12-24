<!-- пакет NET-6 · rev-network · 2026-12-11 · completed · дословно из отчёта субагента -->

# NET-6 — отчёт (zapret / telegram / пробы / прочее Network)

Прочитано целиком: все 19 файлов пакета NET-6 (ZapretProbes, ZapretService, ZapretValidation, TelegramService, SystemTrafficProbe, SystemTrafficProbeWorker, SystemTunnelHealth, ProfileTrafficProbe, FrontProxyProbe, FrontProxyRuntime, ConnectionLatency, StateObservationLog, RoutingTraceCapture, TunDiagnosticPolicy, TrafficMonitorService, AssemblyInfo, ConnectionHealth, TrafficTestResult, FrontProxyConfig, Geodata, GeodataCache) + контекст: ZapretArguments, ProcessHost, ProcessIdentity, PortStartup, PrivateFiles, Repositories, FrontProxySettings, VpnHealthMonitorService, фрагменты ZapretService-потребителей (RuntimeCoordinator, RouterService, MainViewModel, App.xaml.cs).

**P0/P1 не найдено.** жизненный цикл zapret (intent-revision+gate :327-335, lease :312-319, orphan-kill :219-246, fingerprint :655-671) выдерживает гонки запуска/остановки/теста; worker-проба корректна (single-file publish — `scripts/Build-Test.ps1:15` — снимает вопрос переименованного apphost). Находки — ниже.

---

**NET-6a | P2 | src/NetCat.Network/TelegramService.cs:33**
> `if (!System.Text.RegularExpressions.Regex.IsMatch(settings.TelegramWsSecret, "^[a-fA-F0-9]{32}$")) settings.TelegramWsSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();`

- **Условия**: дефолт `TelegramWsSecret = ""` (`Models.cs:155`); `StartAsync` вызывается с `CommittedSnapshot` → `ConfigRepository.CurrentSettings => Snapshot.Read()` — **десериализованная копия** (`Repositories.cs:28`); мутация копии живёт только внутри вызова; `SetTelegramEnabledAsync` (`MainViewModel.cs:1176-1187`) ничего не сохраняет; grep `TelegramWsSecret` — единственная запись вне модели здесь. Путь resume (`App.xaml.cs:163-175`) и перезапуск после обновления (`MainViewModel.cs:1234,1335,1391,1428`) — тот же путь.
- **Что сломается**: секрет и `tg://proxy?...secret=dd…` (`TelegramService.cs:62`) **меняются при каждом старте** (т.е. при каждом автозапуске/рестарте). Telegram-клиент, куда пользователь сохранил прокси по ссылке (`MainWindow.xaml.cs:840-846`), после рестарта NetCat не подключится (несовпадение секрета), пока ссылку не скопируют заново.
- **Как опровергнуть**: тест/пин, что секрет попадает в settings.dpapi и переживает рестарт; либо что раннер принимает любой секрет.

**NET-6b | P2 | src/NetCat.Network/ZapretService.cs:617-620**
> `if (globalCts.IsCancellationRequested && !ct.IsCancellationRequested)`
> `{`
> `    throw new TimeoutException($"Превышен общий лимит времени проверки Zapret ({budget.TotalSeconds:F0}с).");`
> `}`

- **Условия**: throw происходит **внутри finally**, отбрасывая `return best` (строка 544). Auto-select даёт VM-дедлайн `20 + n*(t+5)`, клампится в 45..120 c (`MainViewModel.cs:1665-1671`), а на кандидата закладывается `t+4` (`ZapretService.cs:435`), хотя худший кандидат = StopAsync (до ~15 c, `ProcessHost.cs:181-188`) + готовность 5 c (:383) + пробы t (:465) — на медленных машинах дедлайн истекает легально. При throw `MainViewModel.cs:1677` пробрасывает исключение, и строки 1678-1691 (**копирование `tested.ZapretResults`/`BestZapretByScenario` обратно и `ConfirmValidatedStrategy`**) не выполняются.
- **Что сломается**: при таймауте auto-select теряются уже собранные результаты кандидатов (строки 534-535 пишут их в `tested`-клон) и найденный `best` — пользователь видит «Превышен общий лимит», история проверки за этот прогон исчезает. При отмене пользователем (ct)throw не срабатывает — история сохраняется, т.е. потеря именно за budget-timeout.
- **Как опровергнуть**: тест, где дедлайн истекает после находки best, и best всё равно возвращается/копируется; либо подсчёт худшего времени кандидата из логов ZAPRET_TEST_STRATEGY_*.

**NET-6c | P3 | src/NetCat.Network/ZapretService.cs:607-612**
> `else`
> `{`
> `    await process.StopAsync();`
> `    ReleaseLease();`
> `    ActiveStrategy = ActiveScenario = "";`
> `}`

- **Условия**: TestAsync останавливает процесс в двух местах без `DeleteOwnerRecord` — здесь и на входе в тест (:469). Асимметрия со `StopAsync` (:700), ветвью «нет маршрутов» (:344), catch-ветвью StartInternal (:422) и Dispose (:727), где запись удаляется.
- **Что сломается**: после теста без применённой стратегии owner.json остаётся с мёртвым pid/старым `ownerInstanceId`; файл «врёт» о состоянии, пока zapret остановлен. Практически безвредно (сверка start-time/fingerprint в `IsProcessOwned` :99-107 не позволит ошибочно задувить), но расхождение с остальными путями остановки — скрытая несогласованность владения.
- **Как опровергнуть**: тест, что после теста без best owner.json удалён; либо демонстрация потребителя, которому старый мешал.

**NET-6d | P3 | src/NetCat.Network/ZapretService.cs:92**
> `Log?.Invoke($"ZAPRET_PROCESS state=exited pid={pid} exitCode={code} desired=on");`

- **Условия**: `desired=on` зашит в строке; на то же самое событие (непожданное завершение) второй раз пишет `RuntimeCoordinator.cs:145` с фактическим desired: `Log?.Invoke($"ZAPRET_PROCESS state=exited pid={pid} exitCode={code} desired={(d.ZapretEnabled ? "on" : "off")}");`. Оба обработчика срабатывают на каждый exit вне stopping (`ProcessHost.cs:100`).
- **Что сломается**: при крахе winws в момент, когда пользователь уже выключил zapret (desired=off), в diagnostic.log две строки ZAPRET_PROCESS с противоречивым desired — диагностика расходится сама с собой.
- **Как опровергнуть**: лог-пример или тест, закрепляющий один источник desired-метки.

**NET-6e | P3 | src/NetCat.Network/ZapretProbes.cs:97**
> `if(!json.RootElement.TryGetProperty("op",out var op) || op.GetInt32()!=10)throw new InvalidDataException("Gateway Hello не получен.");`

- **Условия**: `op.GetInt32()` на нечисловом «op» (строка/объект в недоверенном Hello-фрейме) бросает InvalidOperationException, а битый JSON — JsonException (строка 96); catch-фильтр WebSocket-фазы (:76) ловит только `WebSocketException or HttpRequestException or InvalidDataException || OCE` — оба типа исключения **уходят наружу**. Асимметрия: HTTPS-фаза (:65) JsonException ловит.
- **Что сломается**: исключение всплывает из `RunAsync` до `ZapretService.cs:527-532` — весь кандидат помечается «Ошибка запуска», хотя HTTPS-пробы могли быть успешны и результат стратегий стал несравнимым.
- **Как опровергнуть**: тест с hello-фреймом `"op":"10"` / битым JSON, ожидающий один упавший probe вместо ошибки кандидата.

**NET-6f | P3 | src/NetCat.Network/SystemTrafficProbe.cs:83-85**
> `while(replies.Count < sent)`
> `{`
> `    var response = await udp.ReceiveAsync(timeout.Token);`

- **Условия**: ждём **все 8** STUN-ответов в общем 6-секундном бюджете (аналогично `ProfileTrafficProbe.cs:168-177`); `TrafficTestResult.cs:7` требует `UdpReceived == UdpSent`. Потеря 1 пакета из 8 → полный 6-секундный холостой цикл → `Describe(OCE)` = «Истекло время проверки» (:232). При 12,5% потерь секция проходит лишь ~0.875⁸ ≈ 34% прогонов.
- **Что сломается**: на умеренно-lossy туннеле «Текущий TUN» регулярно НЕ ПОДТВЕРЖДЁН, а текст ошибки («Истекло время») маскирует частичную доставку (Summary честно показывает 7/8). Детерминизм/сравнимость: одна потерянная датаграмма весит как полный отказ.
- **Как опровергнуть**: фикстура STUN, роняющая 1 из 8, с ожидаемым успехом; либо продуктовое решение «8/8 или fail», закреплённое тестом.

**NET-6g | P3 | src/NetCat.Network/ConnectionLatency.cs:45**
> `return new(false, -1, "Ошибка соединения: AccessDenied");`

- **Условия**: недостижимо. На attempt==2 `HttpRequestException` не проходит фильтр :38 (`attempt < 2`) и попадает в catch :43, который возвращает результат; цикл завершается только через return.
- **Что сломается**: ничего — мёртвый код с правдоподобным сообщением, сбивающий将来的его чтеца (кажется, что существует сценарий «AccessDenied после 3 попыток», которого нет).
- **Как опровергнуть**: покрытие/трейс, показывающий недостижимость строки.

**NET-6h | P3 | src/NetCat.Network/FrontProxyProbe.cs:51-52**
> `using var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp);`
> `var address = addresses[0]; resolved = address.ToString();`

- **Условия**: из DNS берётся **только первый** адрес; перебора остальных нет. Round-robin A-записей прокси: мёртвый первый адрес → `Unavailable` (:82-86), хотя второй живой.
- **Что сломается**: health-проба и prepare промежуточного прокси дают ложный «недоступен» при живом прокси за的多адресной записью; сравнимость проверок между прогонами зависит от порядка DNS.
- **Как опровергнуть**: тест с двумя адресами, где первый нерезуряемый, ожидающий успех по второму.

**NET-6i | P3 | src/NetCat.Network/SystemTunnelHealth.cs:70**
> `return await ConnectProbeAsync(IPAddress.Parse("172.29.255.1"),new IPEndPoint(IPAddress.Parse("1.1.1.1"),443),token);`

- **Условия**: адрес TUN «172.29.255.1» продублирован литералом в `SystemTrafficProbe.cs:20` (`a.Address.Equals(IPAddress.Parse("172.29.255.1"))`); источник истины — `SingBoxConfig.cs:253-254` (`"172.29.255.1/30"`). Аналогично «1.1.1.1» и 0x01010101 в :57/:70.
- **Что сломается**: при смене TUN-подсети в конфиге (единственная точка изменения) обе системные пробы молча деградируют: «NetCat-TUN address unavailable» / коннект не к тому адресу — при живом туннеле. Дрейф трёх литералов без общего константа.
- **Как опровергнуть**: общий констант/тест, связывающий адрес конфига и адрес проб.

**NET-6j | P3 | src/NetCat.Network/SystemTunnelHealth.cs:64-66**
> `if (client == null || boundPort != sourcePort)`
> `{`
> `    client?.Dispose(); boundPort = sourcePort;`

- **Условия**: HttpClient/handler кешируется и переиспользуется, пока `sourcePort` не изменился; пулированные TCP-соединения к 1.1.1.1 привязаны к прежней генерации TUN-адаптера. После пересоздания TUN (перезапуск sing-box, тот же HealthSourcePort) первое `GetAsync` (:79) идёт по мёртвому/чёрнодыrkому соединению.
- **Что сломается**: один ложный провал health-пробы («Туннель не ответил за 8 секунд» илиex.Message) сразу после восстановления туннеля; следующий провал уходит в новый connect и проходит. Временная рассинхронизация «текущий туннель против показаний».
- **Как опровергнуть**: тест, пересоздающий TUN-фикстуру и ожидающий успеха с первой проверки.

**NET-6k | P3 | src/NetCat.Engine/Geodata.cs:72**
> `"domain_regex" => System.Text.RegularExpressions.Regex.IsMatch(value, n!.ToString(), System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100)),`

- **Условия**: `Contains` (:63-75) на **каждый вызов** вызывает `Match`, который заново парсит всю категорию и аллоцирует словари (:33-59); вызывается из UI-превью правила на каждый хост (`MainWindow.xaml.cs:355`). Таймаут 100 мс на regex бросает `RegexMatchTimeoutException`, который нигде не перехватывается (не входит ни в один catch-фильтр пути).
- **Что сломается**: (1) патологический regex из недоверенного geosite.dat → необработанное исключение в клике предпросмотра правила; (2) на больших категориях (тысячи записей × до 100 мс) превью правил заметно лагает — каждая строка правила перепарсивает категорию.
- **Как опровергнуть**: тест с pathological regex, ожидающий мягкую ошибку; либо бенчмарк парсинга категории на один вызов.

**NET-6l | P3 | src/NetCat.Engine/GeodataCache.cs:25**
> `if(entries.Count>=8) entries.Remove(entries.Keys.First());`

- **Условия**: вытеснение по порядку вставки (FIFO), не LRU — горячая запись не «омолаживается». Ключ — путь+ip (:12); при >8 разных путях баз (несколько portable-установок в одном процессе — см. комментарий :24) ротация циклическая.
- **Что сломается**: при чередовании >8 путей горячая база регулярно вытесняется и перепарсивается (128-МБ файлы, :18; ParseCount растёт) — кэш неbounded-память действительно ограничивает, но хиты не гарантируются.
- **Как опровергнуть**: тест с 9 путями в чередующемся доступе, ожидающий стабильных попаданий.

**NET-6m | P3 | src/NetCat.Network/TrafficMonitorService.cs:29-33**
> `var iface = NetworkInterface.GetAllNetworkInterfaces()`
> `    .FirstOrDefault(n => {`
> `        try { return n.GetIPProperties().GetIPv4Properties()?.Index == interfaceIndex; }`
> `        catch { return false; }`
> `    });`

- **Условия**: адаптер находится только по **IPv4**-свойствам; у IPv6-onlyphysical `GetIPv4Properties()` == null → статистика null → `Sample()` уходит в ветки :198-203/:223-230 и навсегда возвращает `(0,0,…,HasBaseline=false)`.
- **Что сломается**: на IPv6-only физической сети (NetworkSnapshot это допускает — есть `Ipv6Address`/`HasIpv6DefaultRoute`) индикатор трафика всегда нулевой/«нет базовой линии», хотя интерфейс живёт и передаёт.
- **Как опровергнуть**: фикстура-провайдер с IPv6-only-индексом и ожидаемыми мегабитами; либо доказательство, что `physical.Index>0` тогда невозможен.

**NET-6n | P3 | src/NetCat.Engine/ProcessHost.cs + SystemTrafficProbeWorker.cs:37-38**
> `var expected = SHA256.HashData(source);`
> `if(!expected.AsSpan().SequenceEqual(SHA256.HashData(verified)))`

- **Условия**: на каждое измерение — копия exe (:32-34) и **три полных SHA256-прохода**: исходник (:37), копия (:38), и четвёртый — в `VerifiedWorker.AcquireExecutable` (:64 `SHA256.HashData(lease)`). Публикация single-file self-contained (`Build-Test.ps1:15`) — exe порядка ~100 МБ.
- **Что сломается**: секунды накладных расходов на каждый клик «проверить текущий TUN» внутри 50-секундного бюджета (:27) — не сломка, но заметное запоздание на медленных дисках; бюджет уже расходуется и на старт воркера.
- **Как опровергнуть**: замер времени MeasureAsync; либо доказательство, что хэш лекsy не обязателен трижды.

**NET-6o | P3 | src/NetCat.Network/TelegramService.cs:17**
> `public bool Ready => Running && connection != null;`

- **Условия**: готовность фиксируется один раз после `WaitPortAsync` (:52); дальше нет ни port-recheck, ни Exited-обработчика, ни watchdog. «Процесс жив, но не работает» (раннер завис, слушатель умер, socketpair сломался) → `Running==true`, `connection!=null` → `Ready==true`.
- **Что сломается**: UI показывает «Работает · 127.0.0.1:1443» (`MainViewModel.cs:627`), telegram-трафик через прокси молча не идёт, пока процесс не упадёт целиком. Для темы «процесс жив, но не работает» — единственный компонент пакета без живой проверки после старта.
- **Как опровергнуть**: тест, где раннер-фикстура живёт, но закрывает порт, и `Ready` становится false.

**NET-6p | P3 | src/NetCat.Network/ZapretService.cs:262**
> `if (line.Contains("windivert initialized. capture is started.", StringComparison.OrdinalIgnoreCase))`

- **Условия**: готовность winws определяется точной подстрокой его stdout (плюс :270 — по `LastOutput`); таймаут жёстко 5 с (:379, :383). Тесты покрывают только фейковый эмиттер строки (`Candidate12Tests.cs:444-453`); реальный winws версионируется модулем.
- **Что сломается**: смена формулировки/локали вывода в новой версии zapret → вечный `TimeoutException` при запуске, zapret не поднимается вообще (fail-closed, но молчит о причине — в логе только «не подтвердил инициализацию WinDivert в течение 5с»). Версионная хрупкость.
- **Как опровергнуть**: ZapretParity-проба против настоящего winws, закрепляющая фразу; либо тест на несколько версий вывода.

**NET-6q | P3 | src/NetCat.Network/ZapretService.cs:395-398**
> `var identity = ProcessIdentity.CommandFingerprint(p);`
> `if (identity != null) WriteOwnerRecord(pid, pStart, p.SessionId, exePath, identity);`
> `}`
> `catch { }`

- **Условия**: публикация owner-записи обёрнута в глухой `catch { }` + условие `identity != null` (`ProcessIdentity.CommandFingerprint` возвращает null при любом сбое NtQueryInformationProcess/:22-28). При сбое записи winws уже запущен, `ActiveStrategy`/`ObservedState.Owned=true` публикуются (:403-415).
- **Что сломается**: другой экземпляр NetCat (другая сессия; lease — `Local\`, :71) читает owner.json == null → `IsProcessOwned` false (:99-107) → «Уже запущен **сторонний** или недоступный Zapret» — сообщение винит чужой процесс, хотя это был NetCat, просто без записи. Within-одного-экземпляра сценарий не задевает.
- **Как опровергнуть**: тест с `EnumerateProcessesOverride`/null-фингерпринтом, ожидающий честного сообщения об отсутствии записи.

**NET-6r | P3 | src/NetCat.Network/ZapretService.cs:584**
> `statusCallback?.Invoke("Проверка не дала сетевых подтверждений: проверьте тестовый прокси и DNS.");`

- **Условия**: тест, превышенный новой намерением (superseded: :452-456, бросает OCE до единой пробы), попадает в finally с `wasCanceled==false` (его ни один CTS не отменён) и `hasConclusiveProbeResults==false` → ветка :582-585.
- **Что сломается**: пользователю показывается «проверьте тестовый прокси и DNS», хотя прокси был исправен — тест даже не начинался (в логе при этом честно `reason=superseded`, :454). Вводящий в заблуждение user-facing текст.
- **Как опровергнуть**: UI-тест, закрепляющий статус-текст при superseded.

---

## Что назначено, но не прочитано

- **LocalListener.cs** — строки 1-90 (прочитаны 90-163: Owner/EndpointOwner).
- **RouterService.cs** (~1015 строк) — только фрагменты: 344-363, 396-420, 615-654, 790-824 + grep-строки.
- **RuntimeCoordinator.cs** (~1610) — фрагменты: 128-162, 695-739, 860-934, 1498-1517.
- **MainViewModel.cs** (~2036) — фрагменты: 546, 624-641, 660-719, 759-765, 804-808, 1033-1080, 1170-1250, 1554-1580, 1615-1705, 1817-1847 (частично grep).
- **Models.cs** — фрагменты 130-235; **NetworkRecovery.cs** — только grep (SystemTunnelHealthInspector :360-362, TunHealthPolicy :58,:218); **SingBoxConfig.cs** — только grep-строки (96, 147-148, 253-254); **EffectiveRuntimeConfigBuilder** — не читался (TargetSettings для ConfirmValidatedStrategy); **OpenVpnService.FreePort** — 568-582 (хвост не дочитан).
- **tests/NetCat.Tests** — только grep (Candidate12Tests, Candidate32TrafficTruthTests, Candidate32TrafficAndDisplayTests, TrafficProbeUxTests, TelegramConnectCrashTests); **probe-проекты** (ZapretParity и др.) — не читались.
- По правилу не читались: configs.txt, gateway.json, artifacts/, docs/, *.ovpn.