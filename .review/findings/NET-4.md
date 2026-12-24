<!-- пакет NET-4 · rev-network · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-network · пакет NET-4 (слой OpenVPN), перезапуск

Все 18 файлов пакета прочитаны в первом прогоне (по checkpoint); в этом прогоне перепроверены цитаты и довершены две главные находки (точки начисления отказов, сброс `manualAttempt`, видимость состояния в UI). Файлы не менялись, живая система не трогалась, наружу не ходили.

## Находки

### NET-4a | P2 | `src/NetCat.Network/OpenVpnRetryController.cs:40-45,47,149-153` + `src/NetCat.Network/RuntimeCoordinator.cs:106,751-756`

Цитаты:

```
    public static readonly TimeSpan[] DefaultBackoffSchedule =
    [
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(60)
    ];
```

```
    public OpenVpnRetryController(TimeSpan[]? backoffSchedule = null, int maxRetries = 4)
```

```
                    if (manualAttempt || AttemptCount >= maxRetries)
                    {
                        State = OpenVpnRetryState.WaitingForRelevantChange;
                        NextAttemptAt = null;
                    }
```

```
            canStartOpenVpn = OpenVpnRetryController.CanAttempt(ovpnKey, Clock.UtcNow, reason);
            if (!canStartOpenVpn && OpenVpnRetryController.NextAttemptAt.HasValue)
```

Координатор строит контроллер с дефолтами (`RuntimeCoordinator.cs:106`: `public IOpenVpnRetryController OpenVpnRetryController { get; init; } = new OpenVpnRetryController();`).

**Условия.** Включение OpenVPN, сервер недоступен транзиентно 4 раза подряд (покрытия ~5+15+60=80 с: загрузка ноутбука, медленный старт сети/роутера, обслуживание сервера). После 4-го отказа `AttemptCount >= maxRetries` → `WaitingForRelevantChange`, `NextAttemptAt = null` → `ovpnRetryDelay` не вычисляется (`RuntimeCoordinator.cs:752-755`) → планировщик не просыпается; `CanAttempt` возвращает false (`OpenVpnRetryController.cs:68-71`).

**Что сломается.** Сервер поднялся сам собой — единственный наблюдаемый триггер восстановления, который система не видит: retry-key (` desired+settings+physical+реvizии профиля/модуля`) не меняется, физсеть не менялась, поэтому автоповтора нет. VPN остаётся выключенным indefinitely, пока пользователь не нажмёт «retry-network» (`MainWindow.xaml.cs:1055` → `TriggerRetry` → `GrantManualRetry`), не щёлкнет кнопку OpenVPN off→on (`RuntimeCoordinator.cs:156` → `CancelOpenVpnOperation` → `Cancel()` `:48`) или не изменится физсеть/профиль/креды. Состояние видимо пользователю: `MainViewModel.cs:724` — `"OpenVPN: превышен лимит попыток. Ожидание изменения сети или ручного повтора."` Поведение намеренное и зафиксировано тестом (`tests/NetCat.Tests/OpenVpnRetryTests.cs:84-85` — `OpenVpnRetryExhaustionWaitsForRelevantChange`, после исчерпания час шагов clock'а и 12 reconcile — 0 новых запусков), поэтому это дизайн-щель, а не ошибка кода: «сервер вернулся» — самый частый источник транзиентного отказа и единственный не наблюдаемый.

**Как опровергнуть.** Найти источник пробуждения при `WaitingForRelevantChange` без участия пользователя: периодический probe сервера (VpnHealthMonitorService пробует основной VPN, не OpenVPN), `PollRuntimeState` (только проекция UI, `MainViewModel.cs:1074-1080`), физсеть-поллинг (срабатывает только на изменение). Если такого нет — находка верна; проверить сценарием «включить OpenVPN при мёртвом сервере, поднять сервер через 2 минуты, не трогая ничего».

---

### NET-4b | P2 | `src/NetCat.Network/OpenVpnRetryController.cs:87-92,107-112,191` + `src/NetCat.Network/RuntimeCoordinator.cs:1211-1212` (и `:739-745`)

Цитаты (`RecordSuccess` — не сбрасывает `manualAttempt`):

```
            if (!Equals(CurrentKey, key) || State is not (OpenVpnRetryState.Starting or OpenVpnRetryState.Connecting)) return;
            State = OpenVpnRetryState.Connected;
            AttemptCount = 0;
            NextAttemptAt = null;
            LastError = null;
            LastFailureClass = OpenVpnFailureClass.None;
```

(`manualAttempt` сбрасывается только сменой ключа — `RecordAttemptStarted`:)

```
            if (!Equals(CurrentKey, key))
            {
                CurrentKey = key;
                AttemptCount = 0;
                manualAttempt = false;
            }
```

(`GrantManualRetry`:)

```
            AttemptCount = 0; LastError = null; LastFailureClass = OpenVpnFailureClass.None; manualAttempt = true;
```

(точка начисления при отказе запуска — `RuntimeCoordinator.cs:1211-1212`:)

```
                            var failureClass = OpenVpnFailureClassifier.Classify(ex.Message, ex);
                            OpenVpnRetryController.RecordFailure(ovpnKey, failureClass, ProcessHost.Redact(ex.Message), Clock.UtcNow);
```

(вторая точка — datapath-проба, `RuntimeCoordinator.cs:739-740`:)

```
        else if (desired.OpenVpnEnabled && OpenVpnRuntime.DataPathRecoveryRequired &&
            OpenVpnRetryController.State == OpenVpnRetryState.Connected)
```

**Условия.** Пользователь хоть раз нажал ManualRetry (`TriggerRetry`) и подключение **успешно** завершилось (`RecordSuccess`, State=Connected), но `manualAttempt` остаётся true. Затем established-процесс умирает (перезапуск сервера, `OnProcessExited` `OpenVpnService.cs:298-303` не сбрасывает этот флаг; координатор получает `ProcessExited` → `RequestReconcile(OpenVpnStateChanged)` `RuntimeCoordinator.cs:137`), планировщик честно emits StartOpenVpn (State=Connected → `CanAttempt` true), первая же попытка падает → `RecordFailure` → условие `manualAttempt || AttemptCount >= maxRetries` при `AttemptCount=1 < 4`.

**Что сломается.** Утечка флага: один успешный ручной retry навсегда (до смены ключа/Cancel/вкл-выкл) отключает расписание 5/15/60 с для всех последующих разрывов. Разрыв сервера на 10 секунд после истории ручного retry → `WaitingForRelevantChange` сразу, 0 автопопыток; без этой истории те же 4 попытки были бы. Асимметрия поведения от несвязанной истории. Тест `OpenVpnRetryTests.cs:62-63` (`OpenVpnManualTransientRetryGrantsOnlyOneNewAttempt`) покрывает только «ручной отказ → один шанс» (там попытка именно падает); сценарий «ручной успех → поздний разрыв → авторетрай» не покрыт.

**Как опровергнуть.** В фикстуре `OpenVpnBehaviorFixture`: `Fail("Connection reset")` → `Pass` → `Pass(ManualRetry)` (успех: убрать `Attempt`) → `Exit()` → `Pass` → утверждать, что `State == WaitingForRelevantChange` и `Starts` не растёт без ManualRetry. Если где-то ещё `manualAttempt` сбрасывается при успехе (не найдено: grep `manualAttempt` — только `:30,87-92,149,178,191,205,223`) — находка ложна.

---

### NET-4c | P3 | `src/NetCat.Network/OpenVpnSidecar.cs:150-151` vs `:178,217`

Цитаты:

```
                new JsonObject { ["type"] = "direct", ["tag"] = "dns-in", ["listen"] = "127.0.0.1", ["listen_port"] = gateway.DnsPort,
                    ["override_address"] = dns ?? "127.0.0.1", ["override_port"] = 53 }),
```

```
            var dnsPort = DnsUpstreamPort != 53 ? DnsUpstreamPort : string.IsNullOrWhiteSpace(settings.OpenVpnDns) ? link?.DnsPort ?? 53 : 53;
```

```
                config["dns"]!["servers"]![0]!["server_port"] = dnsPort;
```

**Условия.** Сервер пушит DNS-эндпоинт с портом ≠ 53 → `link.DnsPort` ≠ 53 (`OpenVpnService.cs:343`: `DnsPort = string.IsNullOrWhiteSpace(dnsOverride) ? generation.DnsEndpoints.FirstOrDefault()?.Port ?? 53 : 53 };`). Тогда `corp-dns` (transport-режим, `:178`) и destination-DNS (`OpenVpnDestinationDns.cs:35,40`) ходят на pushed-порт, а direct-inbound `dns-in` — резервный путь без туннеля — жёстко в `override_port = 53`.

**Что сломается.** На pushed-порту ≠53 резервный DNS-путь (запросы, не перехваченные `hijack-dns`, и период, когда transport-маршруты не активны) опрашивает 10.x.x.x:53, где резолвера может не быть → таймауты DNS при мёртвом туннеле. Ограниченный сбой: типичный юзер имеет 53; в production `DnsUpstreamPort` нигде не выставляется (дефолт `OpenVpnSidecar.cs:22`, присваивания только в тестах).

**Как опровергнуть.** Фикстура с `dns server 0 address 10.8.0.1 port 5353` (или `link.DnsPort=5353`) и проверкой сгенерированного JSON: если `dns-in.override_port` везде 53 при corp-dns на 5353 — асимметрия подтверждена; если pushed-порт парсером не читается (`OpenVpnPushParser`), находка мертва.

---

### NET-4d | P3 | `src/NetCat.Network/OpenVpnService.cs:262-265`

Цитата:

```
            if(line.Contains("remote",StringComparison.OrdinalIgnoreCase) || line.Contains("connection established",StringComparison.OrdinalIgnoreCase))
            {
                var peer=Regex.Match(line,@"\[AF_INET\]((?:\d{1,3}\.){3}\d{1,3}):\d+");
                if(peer.Success && IPAddress.TryParse(peer.Groups[1].Value,out var ip))lock(candidateGate)transportEndpoints.Add(ip);
            }
```

**Условия.** Парсинг transport-endpoint'ов сервера по stdout openvpn: строка должна содержать «remote»/«connection established» **и** формат `[AF_INET]ip:port`. Формат строк openvpn ничем не закреплён: в тестах grep `AF_INET` — ноль совпадений, фикстур stdout с этим паттерном нет. Потребитель — `transportEndpoints.ToArray()` при активации lease'ов (`OpenVpnService.cs:450`).

**Что сломается.** Если реальные строки openvpn (напр. `TCP connection: established with 203.0.113.5:1194` — без скобок) не матчат regex, `transportEndpoints` пуст → lease-менеджер получает пустой список endpoint'ов; поведение потребителя при пустом списке в этом прогоне не проверено (возможна тихая деградация UDP-pin'а до маршрута по умолчанию).

**Как опровергнуть.** Транскрипт `openvpn --verb 4` (любая версия из bundles): grep строк, содержащих `AF_INET`, и проверка, что хотя бы одна содержит «remote»/«connection established»; либо ассерт в `Candidate18NativeTests` на непустой список endpoints после эмулированного stdout.

---

### NET-4e | P3 | `src/NetCat.Network/OpenVpnService.cs:292,294` + `OpenVpnGenerationMonitor.cs:32`

Цитаты:

```
            return await readyLink.Task.WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
```

```
        catch { await StopAsync().ConfigureAwait(false); throw; }
```

```
    public TimeSpan FragmentTimeout { get; init; } = TimeSpan.FromSeconds(30);
```

**Условия.** Жёсткие 60 с на готовность включают: старт дочернего процесса, TLS-хендшейк, всю цепочку PUSH-фрагментов (окно continuation'а — 30 с на цепочку, `OpenVpnGenerationMonitor.cs:98`), PowerShell-установку маршрутов и datapath-пробу (`CompleteGenerationAsync` вызывается до `TrySetResult`, `:254-258,450`). Медленный корпоративный сервер (TLS + OCSP/CRL, fragmented PUSH у близкого к лимиту таймаута) укладывается в 60 с впритык.

**Что сломается.** При превышении — `TimeoutException` → catch убивает процесс, хотя openvpn мог быть в секунде от готовности; классификатор относит это к TransientNetwork (`OpenVpnRetryController.cs:277` `"TimeoutException"`) → попытка повторяется с нуля (дорого, но самовосстанавливается). Редкий сценарий; тот же таймаут дублируется на `:136` (повторный вход в `StartAsync`).

**Как опровергнуть.** Фикстура: stdout с двумя PUSH-фрагментами, приходящими на 25-й секунде каждого, + медленная `PowerShellOverride`; если готовность укладывается в 60 с — находка не подтверждается.

---

### NET-4f | P3 | `src/NetCat.Network/OpenVpnDestinationGateway.cs:21,77,214,223`

Цитаты:

```
    private readonly SemaphoreSlim capacity=new(512);
```

```
                if(!capacity.Wait(0)){client.Dispose();continue;}
```

```
                    if(answers.Count>=256)answers.Clear();
```

```
                        if(sessions.Count>=256)continue;
```

**Условия.** SOCKS-egress через туннель: >512 одновременных TCP-соединений (много вкладок + keep-alive) — новое соединение принимается и молча закрывается (`client.Dispose()` без diagnostics, в отличие от UDP-пути, где `Diagnostic?.Invoke` есть, `:205`); >256 различных UDP-destination'ов (QUIC-тяжёлый трафик, торренты) — новые сессии дропаются молча (`continue`, без diagnostics), кэш DNS >256 хостов очищается целиком (без LRU).

**Что сломается.** Тихие чёрные дыры без записи в лог: приложение видит «соединение принято и закрыто» / таймаут UDP-потока, диагностика пуста. Сессии ограничены expiry-задачей (`:245`), так что состояние самоисправляемое; порог 256 UDP-сессий достижим на QUIC-нагруженном профиле.

**Как опровергнуть.** Фикстура на 257-й distinct UDP-destination и 513-й TCP-клиент: если дроп сопровождается `Diagnostic` или сессия вытесняется по LRU (а не `continue`) — находка ложна. Двойной `AcquireAsync` (`:224`+`:236`) проверен и **не** находится: `:224` только при создании сессии, `:236` — намеренная reverify на каждый пакет по комментаарию `:234-235`.

---

### NET-4g | P3 | `src/NetCat.Network/OpenVpnGenerationMonitor.cs:70` + `OpenVpnRetryController.cs:285-288`

Цитаты:

```
            if (line.Contains("SIGUSR1", StringComparison.OrdinalIgnoreCase) || line.Contains("RECONNECTING", StringComparison.OrdinalIgnoreCase) || line.Contains("Connection reset", StringComparison.OrdinalIgnoreCase) || line.Contains("Inactivity timeout", StringComparison.OrdinalIgnoreCase))
```

```
        if (text.Contains("server restart", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("restart pause", StringComparison.OrdinalIgnoreCase))
        {
            return OpenVpnFailureClass.RemoteTemporary;
        }
```

**Условия.** `"RECONNECTING"` и `"SIGUSR1"` — единственное вхождение в src, эмitters и фикстур в тестах нет (grep); `"server restart"`/`"restart pause"` в классификаторе RemoteTemporary likewise — открытые строки, привязанные только к предполагаемому stdout openvpn. `"Connection reset"`/`"Inactivity timeout"` покрыты тестами (`OpenVpnRetryTests.cs:63,69`).

**Что сломается.** Если openvpn этих строк не печатает — условия мёртвы (безвредно: `Contains` по строке, ложное срабатывание маловероятно); если печатает в другой формулировке — инвалидация поколения при внутреннем реконнекте не срабатывает, и «запущен, но не работает» detect'ится только по таймаутам. Класс RemoteTemporary при мёртвой строке недостижим → все «сервер перезагружается» отказы идут как Unknown (тоже транзиент, поведение почти то же).

**Как опровергнуть.** grep по транскрипту реального openvpn (verb≥3) на `RECONNECTING|SIGUSR1|server restart`; либо фикстура stdout в тестах поколения.

## Проверено и не подтвердилось (кратко)

- Самоколлизия LAN-политики с туннель-адаптером: `IsVirtualAdapter` исключает «netcat»/«wintun» (`PhysicalNetwork.cs:42`).
- Дорогая per-packet маршрутная съёмка: `RouteTable.CaptureIpv4` — P/Invoke `GetIpForwardTable2` (`RouteTable.cs:100-169`).
- Формат `push-continuation 2` и `dns server 0 address X`: парсер соответствует фикстурам (`OpenVpnGenerationMonitor.cs:91-93`, `Candidate19PushTests`, `NovemberPolicyTests.cs:18`).
- `OnProcessExited` → фаза: `monitor?.Invalidate()` (`OpenVpnService.cs:301`) → обработчик `:239` `phase = host.Running ? Reconnecting : CleanupPending` — корректно.
- Статические `Gates/Pending` журнала — дедлока не найдено; `AwaitPendingAsync` ограничен 12 с (`OpenVpnRouteJournal`).
- Логика `VpnEndpointCircuit` (probe/backoff/generation) — sound.

## Итог по приоритетам

P0/P1 нет: ключевые отказные сценарии имеют подтверждённые пути восстановления (кнопка retry, off→on, смена физсети/профиля — все протестированы: `OpenVpnRetryTests.cs:86-93`, `Candidate24Tests.cs:278-288`). Две P2 (NET-4a, NET-4b) — про липкое `WaitingForRelevantChange`: исчерпание бюджета и утечку `manualAttempt`; пять P3 — про зашитые форматы/пороги и тихие дропы.

## Не прочитано

- Тесты: ~200 из 207 (в этом прогоне тронуты частично: `OpenVpnRetryTests` 1-99, `Candidate24Tests` 485-529 и grep-фрагменты, `Candidate19JournalTests` 1-33, `NovemberPolicyTests` 1-77, `Candidate19StateTests` 1-80, `FullSecurityAuditTests` 170-229, `Candidate18ReconnectTests` — только grep; целиком в первом прогоне — `Candidate19PushTests`).
- `MainViewModel.cs` целиком (фрагменты 315-354, 719-741, 846, 1074-1080 + grep), `RuntimeCoordinator.cs` целиком (фрагменты 35-64, 140-232, 715-789, 1138-1252), `OpenVpnService.cs` (фрагменты 100-174, 232-337, 380-409, 435-474; в первом прогоне — полностью).
- `VpnHealthMonitorService`, `VpnEndpointCircuit`, `OpenVpnRouteJournal`, `OpenVpnPushParser`, `OpenVpnDataPathProbe`, `OpenVpnAddressReadiness`, `OpenVpnDestinationDns`, `OpenVpnGatewayLease` — в этом прогоне не перечитывались (опираюсь на checkpoint первого прогона + grep-строки выше).
- Probe-проекты, `MainViewModel.cs` XAML-логика целиком, `GuardedVpnGateway`/`CorporateDnsGuard` (пакет NET-2), `docs/`, секреты по правилу (`configs.txt`, `gateway.json`, `*.ovpn`, `.env`, `artifacts/`).