<!-- пакет ERR-10 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

Сweep завершён: grep по `catch` во всех пяти src-проектах (Core 61, Engine 42, Updater 51, UI 94, Network 300+ совпадений, ~550 всего) + контекстное чтение ~50 мест + проверка читателей логов и тестового покрытия. Отчёт.

---

# ERR-10 — КАЧЕСТВО ЛОГОВ + sweep catch-блоков по src

## Карта лог-подсистемы (линза е) — кто пишет, кто читает

- **diagnostic.log** — единственный писатель `PumpLogsAsync` (`src\NetCat.UI\MainViewModel.cs:264-337`, файл `:266`, запись `:310`, ротация 8 МБ → `.1` `:309`). Читатели — только скрипты: `scripts\verification\Get-RecentLog.ps1:6`, `Read-ProbeLog.ps1:6`, `Inspect-GuestNetCat.ps1:13`, ~20 acceptance-скриптов (`Run-Candidate25-FullSystemAcceptance.ps1:38` и др.). UI-лог — отдельный in-memory `BatchedLog` (`MainViewModel.cs:321,328`).
- **Редaкция** — единая точка `ProcessHost.Redact` (`ProcessHost.cs:242-249`); все строки проходят через неё в `WriteLog` (`MainViewModel.cs:1065`), в `ProcessHost.ProcessLine` (`ProcessHost.cs:121,124`) и в `RoutingTraceCapture.Capture` (`RoutingTraceCapture.cs:43`). Секреты: URL подписки в лог не попадают (`SUBSCRIPTION id={id} {message}` — `MainViewModel.cs:900`, `SafeMessage` из `SubscriptionClient.cs:30,63-75` без URL); `tg://...secret=...` (`TelegramService.cs:62`) прячется regex'ом схем (`ProcessHost.cs:245`); GUID'ы прячутся (`ProcessHost.cs:247`) — но см. ERR-10e; **пути не скрываются** (`APP_START ... exe={Environment.ProcessPath}` — `App.xaml.cs:238`, `ROUTING_TRACE ... path=` — `App.xaml.cs:129`) — похоже, намеренно.
- **RoutingTraceCapture** — opt-in (`--trace-routing`, `App.xaml.cs:127-132`), файл `routing-trace-*.log` в runtime/, лимиты 256 КБ/60 с (`RoutingTraceCapture.cs:11,23,28`); **читателя у файла нет** (grep по scripts пуст) — путь только логируется. Поdesign-трассировка для человека.
- **StateObservationLog** (`StateObservationLog.cs:1-21`) — heartbeat-дедупликация; читатель `LogTunnelObservation` (`RuntimeCoordinator.cs:321-326`) → строка `TUN_OBSERVE ... coalescedPrevious={repeated}`. Счётчик подавленных дублей попадает в лог — хорошо.
- **SemanticLogCoalescer** (`BufferedLog.cs:24-228`) — классифицирует строки нативных бинарников, в UI даёт 1-ю строку storms + 5 raw-примеров в diagnostic (`:169-177`), сводку по истечении окна (`:206-227`). `BufferedLog.Dropped` доводится до UI/лога как `LOG_OVERFLOW` (`MainViewModel.cs:297-303`) — хорошо.

## Находки

### P2

**ERR-10a | P2 | src\NetCat.Network\SubscriptionScheduler.cs:67-72 | `catch (Exception)` … `failed(sub.Id, $"Не удалось обновить подписку; прежние профили сохранены (повтор через {nextMinutes} мин).");`**
Условие: `refresh(sub)` (подписка → `RefreshSubscriptionAsync`) бросает не-`SubscriptionReadException` — например `InvalidDataException` из разбора документа, IOException из хранилища, что-либо из projection-пути.
Что сломается: исключение теряется целиком — ни тип, ни сообщение не попадают ни в `failed`-сообщение, ни в лог (в отличие от ветки `:60-65`, где есть `sre.SafeMessage`). В diagnostic.log уходит одна и та же универсальная строка;scripts-читатель не различит «сервер отдал битый YAML» и «диск кончился».
Опровергнуть: тест с `refresh` → `throw new InvalidDataException("x")` — проверить, что `failed` получил детализацию (сейчас не получит).

**ERR-10b | P2 | src\NetCat.Updater\ModuleUpdater.cs:270 | `catch { return "Не установлен"; }`**
Условие: `InstalledVersion` читает `metadata\installed.json` (`:261`), `netcat-source.json` (`:265`), `modules.lock.json` (`:267`) — любой IO/JsonException/AccessException внутри метода.
Что сломается: повреждённый или задерёванный метадата-файл неотличим от «модуль не установлен»: UI показывает «Не установлен» и предлагает установку уже стоящего модуля; `CheckWithClassificationAsync` (`:280`) использует ту же версию для классификации обновления. Тип ошибки теряется — в логе ничего нет.
Опровергнуть: тест с испорченным `installed.json` + установленным компонентом — assert, что результат не «Не установлен» (сейчас будет).

**ERR-10c | P2 | src\NetCat.UI\MainWindow.xaml.cs:1029-1031 | `await VM.RunAsync(work);` / `VM.JournalActionStatus = VM.Status;` / `VM.WriteLog($"UI_ACTION page=log action={action} result={(VM.Status == "Готово" ? "ok" : "failed")}");`**
Условие: `VM.Busy == true` (другая `RunAsync`-операция идёт) — `RunAsync` (`MainViewModel.cs:1086`: `if (Busy) return;`) молча не выполняет работу и не трогает `Status`.
Что сломается: классификация `result=ok/failed` берётся из `Status`, который может оставаться от **предыдущей** операции: если прошлый Status == «Готово», журнал пишет `result=ok` для действия, которое не выполнялось вообще; `JournalActionStatus` показывает устаревший успех. Обратно — прошлая ошибка даёт `result=failed` для невыполненного действия.
Опровергнуть: тест — запустить долгую `RunAsync`, затем `RunJournalActionAsync`, проверить, что в JournalActionStatus/логе нет ложного `result=ok`.

**ERR-10d | P2 | src\NetCat.UI\MainViewModel.cs:234 | `catch (Exception ex) { WriteLog("OPENVPN_SELECTION error=" + ex.Message); }`**
Условие: `SelectOpenVpnAsync` бросает — например `InvalidOperationException("Профиль OpenVPN не найден.")` (`:227`); вызывается из сеттера `OpenVpnProfile` (`:558`: `set { if(refreshing)return; UserSelectedOpenVpnProfile(value?.Id); OnPropertyChanged(); }`).
Что сломается: ошибка только в логе — `Status` не обновляется, `NotifyState` не вызывается (асимметрия с `SelectVpnProfileAsync`, где `:199-200` пишет и `Status`). Пользователь выбирает OpenVPN-профиль в combo — комбобокс откатывается к старому значению через `OnPropertyChanged()`, а причина отката видна только на вкладке журнала.
Опровергнуть: тест — `UserSelectedOpenVpnProfile(nonexistentId)`; assert, что `Status` изменился (сейчас нет).

**ERR-10e | P2 | src\NetCat.UI\MainViewModel.cs:162 | `WriteLog($"VPN_PROFILE intent old={GetCurrentDesiredState().SelectedVpnProfileId} new={profileId}");` (также :174 `target={profile.Id}`, :900 `SUBSCRIPTION id={id}`) + src\NetCat.Engine\ProcessHost.cs:247 | `text = Regex.Replace(text, @"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b", "[идентификатор скрыт]");`**
Условие: любая строка, где Guid интерполирован напролом (`{profileId}`, `{id}`, `old={Guid?}`) — `WriteLog` гонит её через `Redact` (`MainViewModel.cs:1065`), а regex скрывает GUID-формат.
Что сломается: ключевые строки журнала теряют субъект: «VPN_PROFILE intent old=[идентификатор скрыт] new=[идентификатор скрыт]», «SUBSCRIPTION id=[идентификатор скрыт] …» — две подписки/два профиля в diagnostic.log неразличимы; коррелировать с остальными строками нельзя. В коду есть готовый обход — `RuntimeIdentityDiagnostic.Alias` (12 hex, переживает редaкцию, `RuntimeIdentityDiagnostic.cs:9-10`), но эти строки его не используют.
Опровергнуть: `WriteLog("id="+Guid.NewGuid())` в тесте и assert на содержимое `Logs` — подстановка «[идентификатор скрыт]» подтвердит.

**ERR-10f | P2 | src\NetCat.Engine\ProcessHost.cs:163 | `try { ObserverError?.Invoke(error); } catch { }`**
Условие: все продакшн-хосты создаются без подписки на `ObserverError` — `RouterService.cs:90` (`core = new(), xray = new()`), `OpenVpnService.cs:17`, `OpenVpnSidecar.cs:11`, `TelegramService.cs:8`, `ZapretService.cs:76`, `TorService.cs:276`; grep-подписки найдены только в тестах (`Candidate32FinalAuditTests.cs:37`, `ProcessHostStopAsyncTests.cs:16`).
Что сломается: канал донесения исключений хендлеров и таймаутов остановки есть, но в приложении не подключён: `ReportObserverError` — no-op. Молча теряются: (1) исключения `Exited`/`Line`/pressure-хендлеров (`:111,120,124`); (2) факты «процесс пережил TerminateJobObject+Kill за 10 с» и «readers зависли на 10 с» (`:184,187,193`) — а именно они описывают залипание sing-box/tor/zapret при остановке (см. комментарий `:196-198` про driver I/O hang). scripts-читатель diagnostic.log видит 15-секундную остановку без единой строки-причины.
Опровергнуть: grep `ObserverError\s*=` по src — только определение `ProcessHost.cs:24`; тест с `ObserverError` подтверждает, что механизм работает, но не что он подключён в продакшне.

**ERR-10g | P2 | src\NetCat.UI\MainViewModel.cs:312 | `catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }`**
Условие: `diagnostic.log` не пишется — диск кончился, файл занят/заблокирован; сюда же ротация `:309` (`File.Move(file, file + ".1", true)`) — если move падает, исключение ловится тем же catch.
Что сломается: строки журнала теряются без следа: `ex` не используется, маркера вроде `LOG_OVERFLOW` нет, UI-строки при этом пишутся (`:315-331`) — расхождение «в UI видно, в diagnostic.log нет» необъяснимо. При вечно падающем move файл растёт свыше 8 МБ без ограничения. diagnostic.log — артефакт для scripts-читателей; они не узнают о потере.
Опровергнуть: тест с read-only каталогом `Store.Root` — assert, что о сбое записи в файл есть хотя бы одна строка в UI-логе.

### P3 — проглоченные исключения и классификация

**ERR-10h | P3 | src\NetCat.Network\RuntimeCoordinator.cs:284 | `try { next(); } catch { /* Projection failure cannot break ordered delivery. */ }`**
Условие: публикация state-changed бросает внутри `DrainPublications`. Практически недостижимо: все три enqueue-точки (`:252,263,273`) идут через `Publish<T>`, который сам ловит и логирует на хендлере (`:1497-1499`: `catch (Exception ex) { Log?.Invoke("RUNTIME_PROJECTION error=" + ex.Message); }`).
Что сломается: второй слой глотания — при исключении в самом `Publish`/`Log` (не в хендлере) событие исчезает без лога; ценой «ordered delivery» это оплачено осознанно, но ноль диагностики. Остальные projection-пути логируют (`:1499`, `VpnHealthMonitorService.cs:272`, `UiProjection` → `MainViewModel.cs:778`) — этот молчит.
Опровергнуть: подписчик, бросający из `StateChanged` — увидим, что лог даёт `RUNTIME_PROJECTION`, а не этот catch.

**ERR-10i | P3 | src\NetCat.UI\MainViewModel.cs:322 | `LogMetrics = $"{(count - last) * 5} строк/с · пропущено {dropped}";`**
Условие: метрика «строк/с» вычисляется как `дельта счётчика × 5` — допущение «ровно 5 итераций пампа в секунду» (итерация = `Task.Delay(200)` `:271`).
Что сломается: при медленной записи в diagnostic.log (`:310`) или занятом dispatcher (`:319 await dispatcher.InvokeAsync`) итерация длится >200 мс → скорость завышается кратно; «пропущено {dropped}» — кумулятивный счётчик, показанный как текущий. Метрика вранья при стрессе — ровно тогда, когда по ней смотрят.
Опровергнуть: замер фактического интервала итераций в тесте с медленным диском.

**ERR-10j | P3 | src\NetCat.UI\MainViewModel.cs:1067-1070 | `if (text.Contains("The requested address is not valid") || text.Contains("WSAEADDRNOTAVAIL"))` / `{` / `NetworkMonitor?.Signal();` / `logQueue.Add("DIRECT_BIND_STALE · refresh scheduled");`**
Условие: классификатор по тексту в самой точке записи лога: любая строка (в т.ч. пользовательские сообщения и вывод бинарников) с этими подстроками вызывает пересъём физической сети и дописывает служебную строку.
Что сломается: хрупкость при смене формулировок (линза д): Winsock-текст локализуем, Go-вывод стабилен, но связь «WSAEADDRNOTAVAIL в любом тексте → stale bind» опосредованная; ложное срабатывание на безобидной строке с «10013»-подобным числом дало бы лишний `Signal()`.额外 строка `DIRECT_BIND_STALE` добавляется без timestamp (в отличие от остальных `:1066`).
Опровергнуть: тест — `WriteLog("... WSAEADDRNOTAVAIL ...")` и assert, что `NetworkMonitor.Signal()` вызван (механизм есть; вопрос — только в устойчивости триггера).

**ERR-10k | P3 | src\NetCat.Core\BufferedLog.cs:62-64 | `if (line.Contains("127.0.0.1:", StringComparison.OrdinalIgnoreCase) &&` / `line.Contains("actively refused", StringComparison.OrdinalIgnoreCase))` / `return SemanticLogCategory.LocalProxyUnavailable;`**
Условие: `Classify` (`:56-101`) — целиком таблица строковых соответствий по выводу sing-box/Winsock: «actively refused», «bad question size», «10053/10054/10065», «Прямой маршрут временно недоступен», жёстко зашитый `127.0.0.1:`.
Что сломается: (1) смена формулировок в Go-бинарниках или локализация рассинхронизирует категории storms — молча всё поедет в `None` (без коалесценции); (2) `Contains("10065")` без границ слова сматчится в «100650» и в номерах портов/IDs → ложный `UnreachableHost`; (3) `127.0.0.1:` пропустит прокси на `[::1]` или `0.0.0.0`. Тесты покрывают 5 из ~11 категорий (см. ERR-10af).
Опровергнуть: подать «dial [::1]:1080: actively refused» и «bytes=100650» — проверить категории.

**ERR-10l | P3 | src\NetCat.Core\BufferedLog.cs:13-14 | `DnsBadQuestionSize,` / `DnsOverflowUnpacking,`**
Условие: enum-члены объявлены, ветки `FormatSummary` для них есть (`:114-117`), но `Classify` (`:56-101`) никогда их не возвращает — DNS-строки идут в `DnsMalformedAggregate` (`:72-75`).
Что сломается: мёртвый код/устаревшие формулировки сводок: читатель кода или скрипт-автор может ожидать отдельную категорию «bad question size», которой в потоке не будет; grep по `DnsBadQuestionSize` даёт только определения.
Опровергнуть: grep `return SemanticLogCategory.DnsBadQuestionSize` по src — пусто.

**ERR-10m | P3 | src\NetCat.Network\RoutingTraceCapture.cs:49 | `if (file.Position + bytes.Length > MaximumBytes) { Dispose(); return informational; }` (+ src\NetCat.Network\RouterService.cs:459 | `if (routingTrace?.Capture(line) != true) Log?.Invoke("sing-box: " + line);`)**
Условие: трассировка включена (`--trace-routing`), sing-box выдал INFO-строк больше 256 КБ за окно 60 с; `Capture` возвращает `informational=true` и после `Dispose()` (`:46`).
Что сломается: INFO-строки после переполнения файла не попадают ни в файл (он закрыт), ни в UI-лог/diagnostic.log (`!= true` → пропуск) — полностью исчезают, пока конфигlevel всё ещё "info" (`RoutingTraceCapture.cs:34-35` понижается только при следующем `Configure`). Тихая дыра в диагностике именно пикового момента (flood INFO).
Опровергнуть: тест с 256+ КБ TRACE/DEBUG — последующие INFO не видны ни в файле, ни в `Line`.

**ERR-10n | P3 | src\NetCat.Network\OpenVpnGenerationMonitor.cs:101 | `if (line.Contains("Initialization Sequence Completed") && !completed && !failed)`**
Условие: готовность OpenVPN определяется по английской фразе в stdout процесса (аналогично маркеру `PUSH_REPLY` выше, `:85-87`).
Что сломается: openvpn локализует часть сообщений; при смене версии/локали формулировки «сходимость» Ready не наступит → 60-секундный таймаут `readyLink` и `IOException("OpenVPN завершился до готовности соединения.")` при живом процессе.
Опровергнуть: grep по тестам — `OpenVpnRetryTests.cs:67` и др. подают синтетические английские строки; тест с русской формулировкой absent.

**ERR-10o | P3 | src\NetCat.Network\OpenVpnService.cs:109-112 | `text.Contains("Algorithm (RC2-40-CBC", ...) || text.Contains("error:0308010C", ...) || (text.Contains("PKCS12"...) && text.Contains("unsupported"...))`**
Условие: `IsLegacyCryptoError` — классификатор OpenSSL-3-специфичных строк (`error:0308010C` — конкретный код OpenSSL 3.x).
Что сломается: при смене OpenSSL в сборке openvpn коды/формулировки меняются → legacy-провайдер не распознаётся, ошибка падает в общий retry вместо `OpenVpnLegacyCryptoException` с понятным сообщением (`:290`). Частично спасён типизированным путём `readyLink` (`:289` вторая disjunct).
Опровергнуть: `Candidate24Tests.cs:355-361` фиксирует текущие формулировки — смена OpenSSL сломает именно их.

**ERR-10p | P3 | src\NetCat.Network\TelegramService.cs:55 | `catch (Exception ex) when (attempt < 2 && (ex.Message.Contains("10013") || ex.Message.Contains("WinError 10013")))`**
Условие: фильтр по подстроке «10013» в произвольном тексте исключения при старте tg-runtime.
Что сломается: «10013» — валидный номер порта (диапазон 1-65535, `:35`); сообщение,Containingное порт 10013 или любое число 10013, ложно трактует как socketpair-коллизию и запускает retry+`PortCollisionException`. Узкий, но реальный ложный фильтр.
Опровергнуть: тест с сообщением «port 10013 in use» без Winsock-кода.

**ERR-10q | P3 | src\NetCat.Network\PortStartup.cs:71 | `throw new SocketException((int)SocketError.AccessDenied);`**
Условие: `ConnectLoopbackAsync` исчерпал 30 попыток (`:61-69`: retry на AccessDenied/AddressAlreadyInUse).
Что сломается: последняя реальная ошибка (NativeErrorCode, тип) заменяется синтетическим AccessDenied — вызывающий код, классифицирующий по `SocketErrorCode` (напр. `NetworkResourcePressure.IsFailure`), recibe неверный тип отказа; диагностика «почему не/connect» сужается до одного класса.
Опровергнуть: тест, где последняя попытка — AddressAlreadyInUse: assert NativeErrorCode (будет 10013 вместо реального).

**ERR-10r | P3 | src\NetCat.Network\OpenVpnRouteJournal.cs:229-231 | `try { await operation.WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false); } catch { }` / `ct.ThrowIfCancellationRequested();` / `throw new TimeoutException("Превышено время операции маршрутов OpenVPN; журнал сохранён для повторной очистки.");`**
Условие: bounded-wait ловит всё; если `operation` упал по своей ошибке (не по отмене) в течение этих 12 с, fault глотается.
Что сломается: исходная ошибка скрипта маршрутов заменяется `TimeoutException` с сообщением про время — при отменённом внешнем ct сообщение «Превышено время…» может врать (операция упала, а не истекла). Тип первой ошибки теряется.
Опровергнуть: тест с `operation` → fault IOException; assert типа финального исключения.

**ERR-10s | P3 | src\NetCat.Network\ZapretService.cs:159 | `catch { }` (в `ReadOwnerRecord`, :148-161; также :145 `DeleteOwnerRecord`)**
Условие: `owner.json` повреждён (частичная запись, битый JSON) или недоступен — `Deserialize`/`ReadAllText` бросает.
Что сломается: `null` — неотличим от «записи нет»: `IsProcessOwned` (`:97-113`) при `ownerRecord == null` всегда false → winws этого/чужого экземпляра считается «неподтверждённым владельцем»; `CheckOtherInstances` может решить, что zapret принадлежит другому процессу. При этом `WriteOwnerRecord` (`:132-135`) сбой пишет в лог, но не передаёт наверх — владельца не станет, хотя zapret работает.
Опровергнуть: тест с битым owner.json — assert поведения `IsOwner`/`CheckOtherInstances`.

**ERR-10t | P3 | src\NetCat.Network\TorService.cs:727 | `catch{}`**
Условие: весь `SaveTransportCache` (`:695-728`: вычисление подписи, запись кэша, `Diagnostic("TOR_TRANSPORT_CACHE_SAVED …")`) обёрнут в голый catch.
Что сломается: при любом сбое (диск, ACL runtime/) кэш транспорта молча не сохраняется — warm start в следующий запуск не сработает, а в diagnostic.log не будет ни строки о причине (в отличие от соседних Diagnostic-вызовов). Успех тоже логируется только на `:725` — «TOR_TRANSPORT_CACHE_FAILED» не существует.
Опровергнуть: grep `TOR_TRANSPORT_CACHE` — только `SAVED`.

**ERR-10u | P3 | src\NetCat.Network\TorService.cs:260 | `catch(SocketResourceExhaustedException){Interlocked.Exchange(ref resourcePressure,1);return [];}`**
Условие: Moat-обнаружение мостов упало по исчерпанию сокетов.
Что сломается: в отличие от соседней ветки `:261-262` (логирует `TOR_BRIDGES discoveryUnavailable=true … errorClass=…`), resource-путь не оставляет строку в логе в момент сбоя; давление всплывает только позже через `:281/:398` (`SocketResourceExhaustedException` с сообщением «Moat allocation»). Диагностика разрыва во времени.
Опровергнуть: тест с броском SocketResourceExhaustedException из discovery — assert Diagnostic-вызова нет.

**ERR-10v | P3 | src\NetCat.Network\FrontProxyRuntime.cs:45-46 | `catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException)` / `{ /* Owned front remains rejecting; no old direct VPN rollback. */ }`**
Условие: `PrepareAsync` с `prepareFailClosed=true`: `tor.StartAsync` бросает.
Что сломается: причина fail-closed-решения не логируется нигде (ср.: `RouterService.cs:247` для того же сценария пишет `TOR_START rejected=true … errorClass=…`); degradation «owned front remains rejecting» виден только по состоянию Snapshot. Для диагностики «почему VPN не включился при Tor-only» не хватает строки.
Опровергнуть: тест — assert, что после failed start в логе есть причина.

**ERR-10w | P3 | src\NetCat.Network\RouterService.cs:475 | `catch(Exception error)when(error is IOException or UnauthorizedAccessException or InvalidDataException){Log?.Invoke("TOR_START rejected=true failClosed=true errorClass="+error.GetType().Name);}`**
Условие: Tor не стартовал (то же в `EnsureTorAsync` `:246-247`).
Что сломается: логируется только имя класса — сообщение исключения (какой именно IO: пин, файл, порт) теряется; `RecordExceptionFailure` в координаторе (`RuntimeCoordinator.cs:1445`) напротив хранит `Redact(error.Message)` — непоследовательная глубина диагностики одного и того же события. После catch выполнение продолжается в torOnly-режиме (`:476`) — «failClosed» виден только по слову в логе.
Опровергнуть: grep `errorClass=` — паттерн встречается и с message-вариант; сравнить формат строк TOR_START vs ACTION.

**ERR-10x | P3 | src\NetCat.Core\SettingsStore.cs:282 | `ReportStorage("PRESENTATION_STATE operation=read result=failed error=" + error.GetType().Name);`**
Условие: чтение/запись `ui-state.json` упала (`:280,299` фильтры IOException/UnauthorizedAccess/InvalidData).
Что сломается: в diagnostic.log (через `Diagnostic += WriteLog`, `MainViewModel.cs:781`) уходит только имя типа — без сообщения и без пути файла; для «почему состояние окна не сохраняется» этого мало. Тот же паттерн в `:300`.
Опровергнуть: тест с read-only каталогом — посмотреть строку в Diagnostic.

**ERR-10y | P3 | src\NetCat.UI\MainViewModel.cs:445 | `catch (Exception error) { WriteLog("Сохранение оформления: " + error.GetType().Name); }`**
Условие: сохранение темы/масштаба не удалось (`:440,445,452,457` — четыре места, один паттерн).
Что сломается: (1) в лог идёт только имя типа, сообщение теряется; (2) `Status` не обновляется — для пользователя сохранение оформления «тихо не сработало» (после рестарта тема откатится, причина — только в логе по имени типа). Линза «устаревший Status»: интерфейс показывает успех, которого не было.
Опровергнуть: тест с броском из `SaveAsync` — assert Status/лога.

**ERR-10z | P3 | src\NetCat.UI\MainWindow.xaml.cs:1052 | `VM.WriteLog("UI_ACTION page=log action=stop-all result=failed");`**
Условие: `StopComponentsAsync` бросил (`:1047-1051`).
Что сломается: причина ошибки уходит в `Status`/`JournalActionStatus` (`:1049-1051`), но не в лог — diagnostic.log содержит «result=failed» без `error=`, и scripts-читатель не восстановит, что именно остановилось плохо (внутри `StopComponentsAsync` ошибки собираются в `errors` — `MainViewModel.cs:368-370` — и тоже не логируются построчно).
Опровергнуть: grep «stop-all result=failed» в логе теста — presence message absent.

**ERR-10aa | P3 | src\NetCat.Network\TorControlSession.cs:105 | `throw new TimeoutException("Tor command exceeded retry budget.");`**
Условие: недостижимая ветка: на attempt=1 исключение `CommandAsync` уже не матчится фильтром `attempt == 0` (`:80-81`) и уходит наружу; итерация всегда завершается return/throw.
Что сломается: мёртвый код + несогласованная классификация: замысел «retry budget exhausted → TimeoutException» не реализуется — вторая попытка бросает сырую ошибку (например, SocketException), и вызывающий код, ожидающий TimeoutException по контракту сессии, получит другой тип.
Опровергнуть: тест, где обе попытки бросают transient — assert фактический тип (будет SocketException, не TimeoutException).

**ERR-10ab | P3 | src\NetCat.Network\SubscriptionClient.cs:254 | `throw new SubscriptionReadException(SubscriptionErrorKind.Tcp, "TCP: сервер отклонил подключение или недоступен.");` (плюс `:224` `Exception? lastError = null;`, присваивания `:243,249`)**
Условие: `PinnedHandler.ConnectCallback` собран: `lastError` пишется в трёх ветках и **нигде не читается**.
Что сломается: все сетевые отказы (refused/unreachable/timeout на разных адресах) схлопываются в одно сообщение; в `ReadAsync` (`:61-76`) внутренние исключения не цепляются к `SubscriptionReadException` (параметр `inner` в конструкторе есть, `:32-33`, но не используется) — в логе «SUBSCRIPTION id=… TCP: сервер отклонил…» не различить DNS-vs-TCP-vs-firewall для диагностики.
Опровергнуть: grep `lastError` в файле — только объявления/присваивания.

**ERR-10ac | P3 | src\NetCat.Engine\ProcessHost.cs:245 | `text = Regex.Replace(text, @"(?i)(socks5?|naive\+https|naive|https?|tg|vless|vmess|trojan|ss|hysteria2|tuic)://[^\s""']+", "[адрес скрыт]");`**
Условие: в выводе бинарника/сообщении встречается URL со схемой вне фиксированного списка (напр. `hysteria://` v1, `wireguard://`, произвольная схема подписки).
Что сломается: такой URL проходит редaкцию целиком — с query-параметрами (возможный токен/uuid в строке запроса). Слово-ключ-редaкция (`:246`) спасает только строки со словами password/secret/uuid и т.п. Список схем нужно синхронизировать с `ProfileImporter.Supported` (`ProfileImporter.cs:90` — там 9 протоколов, здесь 12 шаблонов; расхождение уже сейчас: `hy2` есть в Supported, но не в Redact).
Опровергнуть: `ProcessHost.Redact("dial hysteria://user:pass@host failed")` — assert DoesNotContain("user:pass").

**ERR-10ad | P3 | src\NetCat.Network\TorService.cs:170 | `{foreach(var handler in observers?.GetInvocationList()??[])try{((Action)handler)();}catch{}}` (и `:167` для Changed, `:171` `private void Diagnostic(string line){try{Log?.Invoke(line);}catch{}}`)**
Условие: любой подписчик `AvailabilityLost/BecameReady/Changed/TorSnapshot` бросает (напр. projection-пост при закрытом dispatcher).
Что сломается: исключение хендлера глотается без единого лога — в отличие от ProcessHost (там канал `ObserverError` есть, но не подключён — ERR-10f) и RuntimeCoordinator (`:1499` логирует). Аналогично `UiResponsivenessMonitor.cs:33`: `try{report(snapshot);}catch{}` — сбой отчёта метрик невидим (практически benign: report → WriteLog).
Опровергнуть: тест с броском из Changed-подписчика — assert лог пуст.

### Пробелы тестов

**ERR-10ae | P3 | src\NetCat.UI\MainViewModel.cs:264-337 (PumpLogsAsync) | `var msg = $"LOG_OVERFLOW dropped={dropped - reportedDropped}; total={dropped}";` (:299)**
Не покрыт путь: `LOG_OVERFLOW`-маркер (:297-303), ротация 8 МБ (:309), тихий IO-failure (:312), `LogMetrics` (:322,329). Grep по tests: `LogMetrics|PumpLogs` — пусто; `diagnostic.log` в тестах встречается только как путь для валидации (`Candidate32FunctionalRecoveryTests.cs:46`).
Опровергнуть/закрыть: тест с `BufferedLog` переполнением + smoke-VM — assert появления «LOG_OVERFLOW» в `vm.Logs`.

**ERR-10af | P3 | src\NetCat.Core\BufferedLog.cs:80-88 | `if (line.Contains("connection was aborted", ...) || line.Contains("WSAECONNABORTED", ...) || line.Contains("10053", ...))` → ConnectionAborted (и :84-88 RawReadClosed, :89-90 DirectRouteUnavailable)**
Не покрыты ветки Classify: ConnectionAborted, RawReadClosed, DirectRouteUnavailable. Покрыто: NovemberLoggingTests.cs:10-14 (5 категорий), Beta1Tests.cs:179-213 (UnreachableHost, DnsMalformedAggregate).
Опровергнуть/закрыть: добавить InlineData-строки «WSAECONNABORTED»/«10054»/«Прямой маршрут временно недоступен».

**ERR-10ag | P3 | src\NetCat.UI\MainWindow.xaml.cs:1023-1034 (RunJournalActionAsync)**
Не покрыт Busy-путь (ложный/устаревший `result=` — ERR-10c). Покрыт только happy-path, и тест хрупкий: `Candidate32UiAuditTests.cs:118-139` — живой Dispatcher + цикл ожидания `for(attempt = 0; attempt < 80 && …)` с задержками — verifier будет обходить (зависит от таймингов и очереди dispatcher). Аналогично `GlobalTorUiTests.cs:19` (`Dispatcher.CurrentDispatcher`), `TouchpadScrollTests.cs:241` (WriteLog внутри UI-теста).
Опровергнуть/закрыть: юнит-тест RunJournalActionAsync с занятым VM.Busy.

**ERR-10ah | P3 | src\NetCat.UI\MainViewModel.cs:900 | `(id, message) => WriteLog($"SUBSCRIPTION id={id} {message}"));`**
Не покрыто взаимодействие «журнальные строки с Guid × Redact» (ERR-10e): нет теста, что `SUBSCRIPTION id=…`/`VPN_PROFILE intent …` содержат различимый идентификатор в `vm.Logs`. Redact как таковой покрыт (`Candidate32NaiveAcceptanceTests.cs:65-67`, `NovemberRecoveryStressTests.cs:52`) — но не на этих строках.
Опровергнуть/закрыть: тест — подписка с именем/id, assert, что в Journal-строке id различим.

### Хрупкие тесты (отдельно — verifier обходит)

- `Candidate32UiAuditTests.cs:118-139` — live Dispatcher, 80×ожидание терминальной строки.
- `GlobalTorUiTests.cs:19` — `Dispatcher.CurrentDispatcher` в UiResponsivenessMonitor.
- `TouchpadScrollTests.cs:241` — WriteLog в UI-потоке.
- Детерминированные и изолированные (не трогать): `NovemberLoggingTests.cs:15-30` (ticks-клок), `Beta1Tests.cs:172-214,244-250`, `RoutingTraceCaptureTests.cs` (инжектируемые часы), `ProcessHostStopAsyncTests.cs`.

## Итог по линзам

- **(а) проглоченные**: 7 P2/P3 ключевых потерь — ERR-10a,b,g (Scheduler/ModuleUpdater/PumpLogs), ERR-10f (ObserverError не подключён — главный), ERR-10s,t,u,v,ad.
- **(б) узкие/неверные фильтры**: ERR-10p («10013»-подстрока), ERR-10q (синтетический AccessDenied), ERR-10r (fault→Timeout), ERR-10aa (мёртвая ветка), ERR-10o (OpenSSL-специфика).
- **(в) качество логов**: ERR-10c (ложный ok), ERR-10e (GUID-редaкция убивает идентичность строк), ERR-10w,x,y (тип вместо сообщения), ERR-10z (причина не в лог), ERR-10i (метрика-врань), ERR-10ab (lastError мёртв).
- **(г) секреты**: глобально хорошо — единая Redact в WriteLog; остаётся ERR-10ac (схемы вне списка) и намеренные пути в логах.
- **(д) классификаторы по строкам**: ERR-10j,k,n,o — самая массовая хрупкость; частично спасена тестами (Candidate24Tests для OpenVpnFailureClassifier — 10+ кейсов).
- **(е) структура логов**: карта выше; читатель у diagnostic.log есть (scripts), у routing-trace — нет (by design), у StateObservationLog-счётчиков — есть (coalescedPrevious в строке).

## Не прочитано

- **Network (~20 файлов, только grep-уровень catch-строк, тела не читались)**: SystemTrafficProbeWorker, SocketStartup, WintunAdapter, ManagedTorGateway, GuardedVpnGateway, GuardedDirectGateway (фрагменты), OpenVpnDataPathProbe, OpenVpnDestinationDns, OpenVpnGatewayLease, OpenVpnAddressReadiness, OpenVpnCryptoScope, TorBridgeDiscovery, TorConfiguration, TorConnectionDiagnostics, TorControlClient, NetworkResourcePressure, ProfileTrafficProbe, SystemTrafficProbe, RouteTable, Repositories, CorporateDnsGuard, CorporateDomainGuard, FrontProxyProbe, SocketOwnerInventory. Частично: PhysicalNetworkMonitor (15-64), VpnHealthMonitorService (100-139), NetworkRecovery (275-299), OpenVpnSidecar (240-299), OpenVpnGenerationMonitor (85-123), TorControlSession (25-129), PhysicalNetwork (15-64), ZapretService (95-204), PortStartup (50-158), SubscriptionScheduler (весь, 89 строк).
- **Engine (grep-уровень)**: WinDivertDriverCleanup, OwnedProcess, ModuleIntegrity, ReviewedRuntimeTrust, TorBundleTrust, SubscriptionDocument, SubscriptionMerge, SingBoxConfig, ComponentManifest, GeodataCache, PackageStagingValidator, WindowsExecutableTrust, ProcessIdentity; частично ProfileImporter (88-132). ProcessHost прочитан целиком (20-284).
- **Updater (grep-уровень)**: PortableUpdate, UpdateJournal, UpdateCleanup, PublisherTrust, PublisherCertificateTrust, RecoveryChannel, SignedComponentUpdates, ComponentInstallJournal, ZapretUpdatePreflight, ModuleUpdater.Progress, UpdateProgress; частично ModuleUpdater (258-282, 950-974, 1300-1324), VersionedModuleUpdates (55-79, 460-478), StagedExecutableTrustPolicy/UserApprovedCoreTrust (фрагменты).
- **UI (фрагменты)**: MainViewModel.cs ~700 из ~2036 строк; MainWindow.xaml.cs — 7 мест; App.xaml.cs — 33-155, 219-266 (grep); ExplorerDesktopShell (85-159, 425-454); JournalActionFeedback (10-59, 140-173); UiProjection, ProcessPickerWindow, EditorDialog, FrontProxyEditor, DesktopIdentity, SelectedUpdateInstaller, AutomaticApplicationUpdate, ApplicationMaintenanceScheduler, TrayIconService (60-104), WindowFrame (45-74), StateSmoke — grep-уровень.
- **Core (частично)**: SettingsStore (15-64, 105-179, 270-314), AutostartService (30-109), NetworkOwner (122-206); grep-уровень: ApplicationUpdateResumeStore, AppearancePreference, InterfaceScalePreference, PrivateFiles, ProfileSecurity, SettingsMigration, WindowsExecutableTrust, NetCatResourceManager, RuntimeOrchestration. BufferedLog.cs, SocketPressureClassifier.cs — целиком.
- **Tests**: целиком — NovemberLoggingTests.cs; фрагменты — Beta1Tests (168-252), Candidate32UiAuditTests (100-139), Candidate32FunctionalRecoveryTests (35-55); grep — Candidate24Tests, RoutingTraceCaptureTests, ProcessHostStopAsyncTests, Candidate32FinalAuditTests, Candidate32NaiveAcceptanceTests, NovemberRecoveryStressTests, DirectDiagnosticRoutingTests, GlobalTorUiTests, TouchpadScrollTests, OpenVpnRetryTests, OpenVpnLegacyCryptoTests. Остальные ~190 файлов тестов — не тема пакета (ERR-1…7).
- **По правилу**: configs.txt, gateway.json, *.ovpn, .env, ключи, artifacts/, docs/, старые отчёты — не читались.