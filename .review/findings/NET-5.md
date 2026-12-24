<!-- пакет NET-5 · rev-network · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-network — пакет NET-5 (слой Tor)

Прочитаны целиком: `TorService.cs` (954 строки), `TorControlClient.cs`, `TorControlSession.cs`, `ManagedTorGateway.cs`, `TorConfiguration.cs`, `TorTransportCache.cs`, `TorConnectionDiagnostics.cs`, `TorBridgeDiscovery.cs`, `TorOptions.cs`, `TorRoutingPolicy.cs`, `TorBundleTrust.cs`, `TorUpdates.cs`; из поддержки: `ProcessHost.cs`, `PortStartup.cs`, `TcpListenerRecovery.cs`, `LocalSocksAdmission.cs`, `LocalListener.cs`, `GuardedDirectGateway.cs` (L1-239), `OpenVpnDestinationDns.cs`, `VpnHealthMonitorService.cs`, фрагменты `RouterService.cs` (L1-70, 240-269 + grep), `RuntimeCoordinator.cs` (L416-525, 690-729, 755-829, 1375-1409), `MainViewModel.cs` (L905-949, 955-999, 1220-1264), `RuntimePlanner.cs` (L1-40); тесты: `TorAutoBootstrapTests.cs`, `TorAcceptanceDiagnosticsTests.cs`, `TorPayloadVerificationTests.cs`, `ManagedTorGatewayTests.cs`, `TorOnlyUdpNativeTests.cs`, `BuiltinTorServiceTests.cs`, фрагменты `CleanupStopAndTorExitRegressionTests.cs`, `TorUpdates`-grep.

Общая оценка: слой зрелый — SAFECOOKIE с двойной проверкой владельца, generation-guard в `Publish`, повторная проверка pid/generation в gateway, ограниченный backoff (5/15/30 с, `MaximumRecoveryAttempts=3`) и терминальная защёлка с тестом. P0/P1 не нашёл; два P2 и восемь P3.

---

## Находки

### NET-5a | P2 | TorService.cs:21, 464-466, 898-902

«Тор жив (Ready), но HTTPS-путь мёртв» — детектор есть (payload-проба каждые 30 с), реакции нет.

Цитата (`TorService.cs:21`):
```csharp
    public bool IsReady=>State==TorState.Ready&&Bootstrap==100&&ProcessId>0&&SocksPort>0&&ControlReady&&SocksReady&&CircuitEstablished;
```
Цитата (`TorService.cs:464-466`):
```csharp
                            if(DateTimeOffset.UtcNow>=nextPayloadProbe&&(payloadProbe==null||payloadProbe.IsCompleted))
                            {
                                nextPayloadProbe=DateTimeOffset.UtcNow+TimeSpan.FromSeconds(30);
```
Цитата (`TorService.cs:898-902`):
```csharp
        catch(Exception error)when(error is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            ResetPayloadHttp();
            if(!ct.IsCancellationRequested)Diagnostic($"TOR_PAYLOAD generation={epoch} httpsConfirmed=false errorClass={error.GetType().Name} vpnPayload=not-measured");
        }
```

**Условия возникновения.** Цепь построена (`status/circuit-established=1`), bootstrap=100, SOCKS принадлежит процессу, но `https://www.gstatic.com/generate_204` через SOCKS устойчиво не проходит (мёртвый выход за пределами OR-цепей, DPI на пути exit→gstatic, MTU-чёрная дыра). OR-соединения живы (heartbeat-трафик крутит счётчики, `lastActivity` обновляется, L417), general-цепь не рушится.

**Что сломается.** `State` навсегда остаётся Ready → `IsReady`=true → `AvailabilityLost` не стреляет (L161), gateway/Proxy остаются открытыми, `AwaitingTransport=false` (`RouterService.cs:264`) → координатор доводит до Converged (`RuntimeCoordinator.cs:802-809`). Провал пробы — только `Diagnostic` + поле `NetworkVerified=false` в UI («Проверка передачи данных Tor…», `MainViewModel.cs:937`). В режиме TorOnly health-монитор вообще не опрашивает туннель (`VpnHealthMonitorService.cs:138-148`: `!router.VpnRunning` → без reconcile при `MainVpnEnabled=false`). Пользователь видит «всё проверяется» бесконечно, трафик молча не ходит; восстановление — только руками.

**Как опровергнуть.** Найти потребителя устойчивого `NetworkVerified==false` (restart/RetryAt/эскалация) — grep по src даёт только UI-тексты; либо показать, что при мёртвом пути `circuit-established` неизбежно падает в 0 (тогда сработает штатная цепочка IsReady→AvailabilityLost).

---

### NET-5b | P2 | TorService.cs:56, 419-424, 524, 660-666

В Auto-режиме суммарный лимит 6 минут может истечь раньше, чем каскад исчерпает все стадии — терминальная Error-защёлка без попытки Meek.

Цитата (`TorService.cs:56`):
```csharp
    internal TimeSpan BootstrapAttemptLimit {get;set;}=TimeSpan.FromMinutes(6);
```
Цитата (`TorService.cs:422-424`):
```csharp
                        if(!hadReady&&(options.BridgeMode!=TorBridgeMode.Auto&&(stallElapsed>BootstrapStallLimit||stageElapsed>BootstrapAttemptLimit)
                            ||options.BridgeMode==TorBridgeMode.Auto&&overallElapsed>BootstrapAttemptLimit))
                            throw new TorBootstrapUnavailableException("Bootstrap не продвигается. Проверьте доступность сети и укажите действующие мосты.");
```
Цитата (`TorService.cs:665`, худшая стадия):
```csharp
            AutoTransportStage.BundledSnowflake=>progress<=15?stallElapsed>=Cap(60):stallElapsed>=Cap(45)||stageElapsed>=TimeSpan.FromSeconds(120),
```

**Условия возникновения.** `overallElapsed` считается от `autoAttemptStarted` — один раз на worker (L179, L419), а не на поколение; переключение стадии создаёт новое поколение, но таймер не сбрасывает. Если каждая стадия выжигает свой `stageElapsed`-кап при progress>10 (Direct 45 с + CachedDirect 45 + CachedBridges 50 + MoatObfs4 55 + BundledObfs4 50 + BundledSnowflake 120 = 365 с, L660-665) плюс overhead запуска tor-процесса на каждое поколение (~1-5 с × 6), лимит 360 с истечёт внутри BundledSnowflake — до BundledMeek дело не дойдёт.

**Что сломается.** `TorBootstrapUnavailableException` → терминал (L524: `error is TorBootstrapUnavailableException` → Publish Error, `ready.TrySetException`, break) → защёлка (L111) до смены ключа/ручного рестарта; кэш транспорта удаляется (L526-529), следующий ручной запуск — снова холодный каскад. В тяжёлоблокирующей сети, где работает только Meek, туннель не поднимется без ручного вмешательства, хотя запасная стадия есть.

**Как опровергнуть.** Показать реалистичный каскад, где хотя бы одна стадия завершается быстрее своего стage-капа и сумма < 360 с + overhead (типичный успех на одной из первых стадий). Тест `ColdAutoCascade...` (`TorAutoBootstrapTests.cs:209-211`) использует сжатые лимиты (900 мс / 25 с) и этот сценарий не покрывает.

---

### NET-5c | P3 | TorControlSession.cs:54, 80-81, 105

`TimeoutException("Tor command exceeded retry budget.")` — недостижимый код; ошибка последней попытки никогда не маскируется, но и никогда не сообщается как «budget».

Цитата (`TorControlSession.cs:105`):
```csharp
        throw new TimeoutException("Tor command exceeded retry budget.");
```
Цитата (`TorControlSession.cs:80-81`, фильтр catch):
```csharp
            catch (Exception error) when (!overallToken.IsCancellationRequested && attempt == 0 &&
                (error is EndOfStreamException or SocketException or OperationCanceledException || error is IOException { InnerException: SocketException }))
```

**Условия возникновения.** Любая вызываемая команда. На attempt=1 фильтр требует `attempt == 0` — ложь, поэтому исключение второй попытки всегда покидает метод; первая попытка либо возвращает результат, либо (при транзиентной ошибке) обнуляет клиент и даёт ход второй. Цикл завершается штатно невозможно.

**Что сломается.** Ничего функционально; мёртвая строка + сообщение про «retry budget», которое не попадёт ни в `LastFailure`, ни в лог. Сопутствующее: причина первой транзиентной ошибки теряется, если вторая попытка успешна ( Приемлемо, но стоит знать).

**Как опровергнуть.** Найти путь управления, где обе итерации цикла завершаются без return/throw.

---

### NET-5d | P3 | ManagedTorGateway.cs:27-31; TcpListenerRecovery.cs:18-21

Accept-цикл front-гейтвея умирает окончательно на нетранзиентном `SocketException`; порт остаётся занятым, но соединения больше не принимаются.

Цитата (`ManagedTorGateway.cs:29-30`):
```csharp
        try{while(!lifetime.IsCancellationRequested){var c=await TcpListenerRecovery.AcceptAsync(listener,lifetime.Token);var lease=admission.TryAccept();if(lease==null){c.Dispose();continue;}_=Serve(c,lease);}}
        catch(Exception e)when(e is SocketException or OperationCanceledException or ObjectDisposedException){}
```
Цитата (`TcpListenerRecovery.cs:18-21`, перечень транзиентных):
```csharp
            catch (SocketException e) when (e.SocketErrorCode is
                SocketError.NoBufferSpaceAvailable or SocketError.ConnectionAborted or
                SocketError.ConnectionReset or SocketError.NetworkReset or SocketError.NetworkDown or SocketError.Interrupted or SocketError.TryAgain or SocketError.TimedOut)
```

**Условия возникновения.** `AcceptTcpClientAsync` бросает `SocketException` с кодом вне списка (напр. `Fault`/`OperationAborted` — редкие Winsock-сбои). `TcpListenerRecovery` ретраит только восемь кодов; остальной выбрасывается, `catch` в `Accept()` глотает, задача завершается.

**Что сломается.** Listener привязан (порт жив, `Port` отвечает), но никто не принимает: новые dial'ы sing-box к front-эндпоинту копятся в backlog, после переполнения — таймауты. TorOnly-транспорт тихо встаёт до следующей инвалидации/рестарта. Тот же паттерн в `GuardedDirectGateway.AcceptAsync` (`GuardedDirectGateway.cs:92-96`) — носитель PT-канала Tor.

**Как опровергнуть.** Показать, что на loopback-TcpListener нетранзиентный `SocketException` при accept на практике не возникает (или добавить код в список ретраев).

---

### NET-5e | P3 | TorConfiguration.cs:77-80, 93; TorService.cs:346

`pt_config.json` — недоверенная схема: не-строковый элемент массива bridges даёт `InvalidOperationException`, который не покрыт ни одним catch-фильтром.

Цитата (`TorConfiguration.cs:79`):
```csharp
        var lines=node.Select(n=>n?.GetValue<string>()??"").Where(s=>!string.IsNullOrWhiteSpace(s)).ToArray();
```
Цитата (`TorConfiguration.cs:93`, catch в `AllowedPtHosts`):
```csharp
            catch(Exception error)when(error is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException){}
```

**Условия возникновения.** В подписанном бандле `pt_config.json` элемент `"bridges"."obfs4"` (или snowflake/meek) не является строкой (число/объект). `JsonNode.GetValue<string>()` бросает `InvalidOperationException`. В `AllowedPtHosts` фильтр (L93) его не ловит → исключение уходит в поколение (`TorService.cs:346`); прямые вызовы `BundledBridges` (`TorService.cs:313/318/323/344`) — там ловит любой catch поколения.

**Что сломается.** До 3 циклов восстановления с cryptic `LastFailure` вида «Instance of JsonValue[...] has value kind ...», затем терминальная Error. Файл хэш-верифицирован (бандл), т.е. сценарий требует битого/ручного пакета — редкий, но «чужой ответ» тут не отбракован по схеме.

**Как опровергнуть.** Показать, что формат pt_config.json гарантирован бандлом (тесты `TorAutoBootstrapTests.cs:17-37` парсят чистый bundle) — тогда достаточно записать ограничение в инвентарь бандла.

---

### NET-5f | P3 | TorService.cs:446-451 (запрос), 400 (бюджет 8 с)

Пока страна exit-узла неизвестна GeoIP, `GETINFO ip-to-country` отправляется каждую секунду polling-цикла в общем с основным GETINFO 8-секундном бюджете.

Цитата (`TorService.cs:448-449`):
```csharp
                            var cachedCountry = Volatile.Read(ref exitCountryCode);
                            var country = cachedCountry.Length==2 ? cachedCountry : TorConnectionDiagnostics.Country(await control.CommandAsync("GETINFO ip-to-country/"+exit.Address,query.Token).ConfigureAwait(false),IPAddress.Parse(exit.Address));
```

**Условия возникновения.** Ready + валидный exit + `TorConnectionDiagnostics.Country` вернул `""` (tor-GeoIP отдал `"??"` для exit-IP — `TorConnectionDiagnostics.cs:26`). `exitCountryCode` не становится 2-буквенным → условие L448 не кэшируется → команда повторяется на каждой итерации (L514: `Task.Delay(TimeSpan.FromSeconds(1))`).

**Что сломается.** Удвоенный control-трафик на секунду; обе команды делят один `query`-токен на 8 с (L400) — медленный GeoIP-ответ 소비ет бюджет polling-цикла → OCE → перезапуск всего поколения (убийство tor-процесса) ради косметического поля страны.

**Как опровергнуть.** Показать, что bundled GeoIP покрывает все вероятные exit-IP (кэш ставится после первого 2-буквенного ответа), или что латентность `ip-to-country` пренебрежимо мала.

---

### NET-5g | P3 | TorService.cs:102, 617-624; TorTransportCache.cs:30

Ключ конфигурации не включает `physical.Dns`/`DefaultRoute`, а резолвер PT-хостов и сигнатура кэша транспорта — включают. Асимметрия при смене DNS на том же адаптере.

Цитата (`TorService.cs:102`):
```csharp
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{Options=copy,physical.Name,physical.Index,physical.Address,physical.Ipv6Address,physical.HasIpv6DefaultRoute}))));
```
Цитата (`TorTransportCache.cs:30`):
```csharp
        var raw = $"{network.Name}|{network.DefaultRoute}|{network.Dns}";
```

**Условия возникновения.** АдAPTER сменил DNS-сервер (или default route), не меняя Name/Index/Address. Worker жив, ключ не изменился → `StartAsync` возвращает по L108, поколение не перезапускается. `ResolvePtHostAsync` строит `OpenVpnLink` из захваченного `physical` (L620-621) — старый DNS остаётся в ходу до следующего поколения. При этом `TorTransportCache.ComputeSignature` (L30) включает Dns/DefaultRoute → warm-кэш инвалидируется, хотя worker не рестартуется.

**Что сломается.** Для snowflake/meek-стадий резолв PT-хостов по мёртвому старому DNS → IOException → стагнация стадии; при живом новом DNS — потеря актуальности. Ограниченный сбой, лечится сменой любого поля ключа.

**Как опровергнуть.** Показать, что PT-резолв в поколении не зависит от `physical.Dns` (напр., всегда через кэш ОС), или что смена DNS без смены Address/Index на живом workerе практически не встречается.

---

### NET-5h | P3 | TorService.cs:537; MainViewModel.cs:940-949

`RetryAt` публикуется в снапшоте Recovering, но не читается ни одним потребителем — время до ретрая пользователю не видно.

Цитата (`TorService.cs:537`):
```csharp
                    Publish(new(TorState.Recovering,0,0,0,epoch,Snapshot.Version,"Восстанавливаю встроенный Tor. Прямой обход VPN выключен.",RetryAt:DateTimeOffset.UtcNow+delay,Stage:TorStartupStage.Recovering,LastFailure:ProcessHost.Redact(error.Message)));
```

**Условия возникновения.** Любая recovering-итерация (failures=1 → 5 с, failures=2 → 15 с, `RuntimePlanner.cs:8-14`).

**Что сломается.** `TorStatus`/`TorCardStatus`/`TorDiagnosticDetails` показывают «Восстанавливается» / «Восстановление соединения…» без ответа «когда». Grep по src: `RetryAt` встречается только в `TorService.cs:15,545` и в чужих полях `NextRetryAt` (RuntimeCoordinator/RuntimeOrchestration) — консюмера нет.

**Как опровергнуть.** Найти в UI/трее потребление `TorSnapshot.RetryAt`.

---

### NET-5i | P3 | TorService.cs:386, 400; TorControlSession.cs:50-58

8-секундный токен вызывающей стороны обнуляет retry-бюджет control-сессии для polling-команд.

Цитата (`TorService.cs:400`):
```csharp
                        using var query=CancellationTokenSource.CreateLinkedTokenSource(ct);query.CancelAfter(TimeSpan.FromSeconds(8));
```
Цитата (`TorControlSession.cs:57-58`):
```csharp
            using var attemptDeadline = CancellationTokenSource.CreateLinkedTokenSource(overallToken);
            attemptDeadline.CancelAfter(TimeSpan.FromSeconds(8));
```

**Условия возникновения.** `overallDeadline` (15 с, L51) связан с `query.Token` (8 с) → общий бюджет 8 с; attempt-дедлайн тоже 8 с. Транзиентный сбой на t≈8 с (медленный tor, EndOfStream на исходе) оставляет второй попытке ~0预算; фильтр требует `!overallToken.IsCancellationRequested` (L80) — при одновременной отмене обеих CTS ретрай скорее всего не выполнится.

**Что сломается.** Замысел «bounded re-authentication after transport loss» (комментарий L5) для polling-команд работает только при быстрых отказах; медленный таймаут → OCE → перезапуск поколения (убийство tor) вместо переаутентификации. Для country-lookup (25-секундный вызов, L866) ретрай работает.

**Как опровергнуть.** Показать, что таймауты GETINFO всегда укладываются с запасом < 8 с, либо что перезапуск поколения дешевле ретрая в этой ветке.

---

### NET-5j | P3 | TorUpdates.cs:14-15

Два независимых `Regex.Match` по странице листинга: версия ядра и версия бандла могут разъехаться.

Цитата (`TorUpdates.cs:14-15`):
```csharp
        var core=Regex.Match(page,@"(?i)Tor\s+(0\.[0-9]+\.[0-9]+\.[0-9]+)");
        var bundle=Regex.Match(page,@"https://dist\.torproject\.org/torbrowser/([0-9.]+)/tor-expert-bundle-windows-x86_64-\1\.tar\.gz");
```

**Условия возникновения.** Перестановка порядка на странице `download.torproject.org/tor/` или появление версии, для которой expert-бандл ещё не опубликован: `core` берёт первое совпадение текста, `bundle` — первую ссылку. `ModuleRelease.Version` = версия ядра, а tarball — другого релиза.

**Что сломается.** Метаданные обновления с версией, не соответствующей содержимому бандла; downstream (`TorBundleTrust.Describe`) сверяет бандл сам с собой, поэтому расхождение всплывёт только в списке модулей/UI. Сам файл — зона UPD-1, здесь только сетевой парсинг ответа.

**Как опровергнуть.** Показать текущую вёрстку страницы (первое «Tor X.Y.Z.W» = версия первого бандла) или тест-фикстуру страницы — в тестах фикстуры не нашёл (grep `download.torproject.org/tor` по tests пуст).

---

## Проверено и признано чистым (ключевые якоря)

- **SAFECOOKIE** (`TorControlClient.cs:20-44`): проверка владельца до connect (L23), повторная после аутентификации (L38), HMAC с двухсторонними ключами (L45-49), обнуление cookie/nonce (L43), cookie≠32 → IOException (L30). Ответ 650 draining (L61), лимиты 1 МБ/16 КБ на строку (L60, L79).
- **Очистка поколения** (`TorService.cs:540-570`): `expectedExit` до отмены, `processLifetime.CancelAsync`, payload-probe ≤3 с, graceful `SIGNAL SHUTDOWN` ≤3 с со свежим control-клиентом, `process.StopAsync`, `currentTorPid=0`, `ResetPayloadHttp`, удаление только своего run-каталога.
- **Generation-guard** (`TorService.cs:159`): отставшие publish отбрасываются; `VerifyPayloadAsync` перепроверяет snapshot перед записью доказательств (L833, L841, L873).
- **Front-гейтвей** (`ManagedTorGateway.cs:54-72`): после connect к tor-SOCKS повторная проверка owner/generation/pid — «мёртвый tor не перенаправляет на чужой процесс со старым портом»; тесты `ManagedTorGatewayTests.cs:24-45`.
- **Backoff/ретраи**: `RuntimePlanner.GetBackoff` 5/15/30 с (`RuntimePlanner.cs:8-14`), `MaximumRecoveryAttempts=3`, терминальная защёлка `TorService.cs:111` + тест `TorAcceptanceDiagnosticsTests.cs:107-124` (25 повторных StartAsync не накапливают поколения).
- **Пробы идут через туннель**: payload-проба и exit-проба — через SOCKS tor (`TorService.cs:790`, `TorConnectionDiagnostics.cs:81`); Moat-обнаружение — привязано к физ NIC, не зависит от tor (`TorBridgeDiscovery.cs:12-13, 24-47`). Ложноположительного «всё хорошо при мёртвом туннеле» нет — кроме NET-5a.
- **Кэш транспорта** сохраняется только после HTTPS-подтверждения и TorProjectConfirmed (`TorService.cs:471, 888-891`; тест `TorPayloadVerificationTests.cs:41-70`).

---

## Не прочитано

- **Тесты (не открыты)**: `BuiltinTorLifecycleTests.cs`, `BuiltinTorFoundationTests.cs`, `BuiltinTorPolicyTests.cs`, `BuiltinTorVpnAcceptanceTests.cs`, `TorBridgeDiscoveryTests.cs`, `TorPhysicalCarrierTests.cs`, `TorComponentInstallTests.cs`, `GlobalTor{Ui,Transition,Routing,NativeAcceptance}Tests.cs`, `Zapret2AndTorLatencyTests.cs`, `FullSecurityAuditTests.cs` (только grep), `CleanupStopAndTorExitRegressionTests.cs` (L90-169), `RealAppAcceptance/Program.cs` (L420-509).
- **Фрагменты вместо целого**: `RouterService.cs` (L1-70, 240-269 + grep по Tor), `RuntimeCoordinator.cs` (L416-525, 690-729, 755-829, 1375-1409), `MainViewModel.cs` (L905-999, 1220-1264), `GuardedDirectGateway.cs` (L1-239, UDP-ассоциация не дочитана), `LocalListener.cs` (L1-163).
- **Не проверялось без живой системы**: фактический wire-формат многострочного GETINFO у настоящего tor (данные circuit-status приходят как продолжение `250-`, иначе `TorControlClient.CommandAsync` вернётся раньше на `line[3]==' '` — L69; косвенно подтверждён фикстурой `CleanupStopAndTorExitRegressionTests.cs:127-137` и парсингом `RealAppAcceptance/Program.cs:431-440`, но не запуском); вёрстка страницы `download.torproject.org/tor/` (NET-5j); embedded `TrustedTor.json` и содержимое tor-модуля; `configs.txt`/`gateway.json`/`*.ovpn` — по правилу не читались.