<!-- пакет SEC-5 · rev-security · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-security — пакет SEC-5 (NetCat.Network, 18 файлов)

Покрытие: все 18 файлов пакета прочитаны целиком; контекст вне пакета — OwnedProcess.cs, ProcessIdentity.cs (целиком), ProcessHost.cs:80-199, TorConnectionDiagnostics.cs:60-139, TorOptions.cs, RuntimeCoordinator.cs:315-374, NetworkRecovery.cs:340-371, app.manifest, grep по MainViewModel/ZapretService/TorService. Структуры MIB_IPFORWARD_ROW2/MIB_TCPROW_OWNER_PID и смещения верифицированы ранее (rowSize=104, table+8, TCP-таблицы 24/56 байт) — расхождений с кодом нет.

---

**SEC-5a | P2 | src/NetCat.Network/LocalListener.cs:152-153 |**
`if (Marshal.ReadByte(row, 8) * 256 + Marshal.ReadByte(row, 9) == port)`
`return Marshal.ReadInt32(row, 20);`
| **Условия:** два и более слушателя на одном локальном порту с разными адресами (Windows допускает сосуществование `0.0.0.0:P` и `127.0.0.1:P`); таблица запрашивается без сортировки (LocalListener.cs:95 — `GetExtendedTcpTable(table, ref bytes, false, 2, 3, 0)`), порядок строк не гарантирован; дополнительно `Owner(int port)` видит только family=2 — IPv6-only слушатель на том же порту невидим.
**Что сломается:** метод возвращает PID первой совпавшей строки, тогда как родственные перегрузки неоднозначность отвергают — `return owners.Count == 1 ? owners.Single() : 0` (LocalListener.cs:125), `return owners.Length==1?owners[0]:0` (LocalListener.cs:19, 39), и TorService использует безопасную перегрузку (TorService.cs:410). Решения о порте принимаются по порядку строк таблицы: RouterService.cs:498-503 и WaitPortAsync (RouterService.cs:798-799, 807-812 — `if(owner!=0 && owner!=process.Id)throw new PortCollisionException`), TelegramService.cs:36 — порт, фактически занятый ядром, может быть объявлен чужим (откат конфигурации/релокация), либо принят, пока для части адресов его затеняет другой процесс.
**Как опровергнуть:** если для таблицы класса 3 гарантируется отсутствие двух строк с одним локальным портом (или порядок строк детерминирован и известен) — ветвь недостижима.

**SEC-5b | P3 | src/NetCat.Network/TelegramService.cs:38 |**
`PrivateFiles.ProtectDirectory(runtime,new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator));`
| **Условия:** манифест требует полные права (`level="requireAdministrator"`, src/NetCat.UI/app.manifest:1); OwnedProcess.Start вызывает CreateProcessW без манипуляции токеном (OwnedProcess.cs:63 — `if(!CreateProcess(executable,command,0,0,true,flags,envBlock,directory ?? Path.GetDirectoryName(executable),ref startup,out created)) throw new Win32Exception();`); в пакете нет ни одного dropping-token пути.
**Что сломается:** ничего не ломается — наблюдение темы «повышенные права»: все дети (sing-box RouterService.cs:338/596, xray RouterService.cs:596, tor TorService.cs:372, lyrebird, winws ZapretService.cs:375, openvpn, NetCat.Telegram.exe TelegramService.cs:51) наследуют полный admin-токен; компрометация любого нативного ребёнка = права администратора. Проверка `IsInRole(Administrator)` на строке 38 при этом манифесте всегда истинна (ветвление `administratorsOnly` в PrivateFiles.ProtectDirectory фактически вырождено).
**Как опровергнуть:** если algum-то из детей сбрасывает токен (CreateProcessWithToken/фильтрованный токен/отдельная сессия) или манифест будет asInvoker — находка ложна.

**SEC-5c | P3 | src/NetCat.Network/ZapretService.cs:395-398 |**
`var identity = ProcessIdentity.CommandFingerprint(p);`
`if (identity != null) WriteOwnerRecord(pid, pStart, p.SessionId, exePath, identity);`
`catch { }`
| **Условия:** CommandFingerprint возвращает null (NtQueryInformationProcess class 60 не отработал или needed>1MB — ProcessIdentity.cs:21-27), либо GetProcessById/StartTime бросает — `catch { }` глотает; аналогично WriteOwnerRecord глотает ошибку записи (ZapretService.cs:132-135 — `Log?.Invoke($"Не удалось записать owner.json: {ex.Message}");`).
**Что сломается:** owner.json не пишется; при следующем запуске с осиротевшим winws от прошлой копии NetCat CheckOtherInstances не подтверждает владение (`ownerRecord == null` → false, ZapretService.cs:99) и бросает «Уже запущен сторонний или недоступный Zapret» (ZapretService.cs:249-251) — fail-closed с вводящим в заблуждение сообщением о собственном процессе; пользователь вынужден убивать winws вручную.
**Как опровергнуть:** если для ребёнка той же сессии CommandFingerprint никогда не возвращает null и запись owner.json никогда не падает — ветвь недостижима.

**SEC-5d | P3 | src/NetCat.Network/ZapretProbes.cs:97 |**
`if(!json.RootElement.TryGetProperty("op",out var op) || op.GetInt32()!=10)throw new InvalidDataException("Gateway Hello не получен.");`
| **Условия:** другая сторона (Discord через winws/SOCKS5-прокси) присылает `"op"` не числом (строка/булево), фрагментированное текстовое сообщение или невалидный JSON (строка 96 `JsonDocument.Parse`).
**Что сломается:** `GetInt32()` на не-числе бросает InvalidOperationException (семантика JsonElement, см. также websearch-проверку), невалидный JSON — JsonException; ни то, ни другое не входит в catch-фильтр вызывающего `ex is WebSocketException or HttpRequestException or InvalidDataException` (ZapretProbes.cs:76), в отличие от фильтра HTTP-фазы с JsonException (ZapretProbes.cs:65). Исключение уходит из RunOneAsync через Task.WhenAll (ZapretProbes.cs:40) и роняет весь тест Zapret (ZapretService.cs:475, 502) вместо отказа одного пробa; строка 92 (`received.MessageType!=WebSocketMessageType.Text`) дополнительно отвергает Continue-кадры фрагментированного сообщения.
**Как опровергнуть:** если Discord Gateway всегда присылает однокадровый текст с числовым `op` и валидным JSON — ветвь недостижима.

**SEC-5e | P3 | src/NetCat.Network/SystemTunnelHealth.cs:83 |**
`catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException)`
| **Условия:** клиент берётся под `lifetimeGate` (строки 61-75, `activeClient = client;`), а используется вне лока (строка 79 `await activeClient.GetAsync(...)`); Dispose() диспоузит клиента в полёте (строка 22 `client?.Dispose(); client = null;`; вызов MainViewModel.cs:1812), либо второй CheckAsync с другим sourcePort диспоузит клиента первого (строка 66 `client?.Dispose(); boundPort = sourcePort;`).
**Что сломается:** ObjectDisposedException не покрыт фильтром строки 83 → уходит из CheckAsync вместо DelayResult; потребитель CheckTunnelHealthFunc (MainViewModel.cs:864) получает faulted task; монитор-цикл глотает его в лог (PhysicalNetworkMonitor.cs:72 — `catch (Exception ex) { coordinator.Log?.Invoke($"NETWORK_OBSERVATION unknown error={ex.Message}"); }`), т.е. сбой тихо деградирует в строку лога.
**Как опровергнуть:** если GetAsync уже начатого запроса после Dispose обработчика не бросает ObjectDisposedException (завершается штатно) — гонка безвредна.

**SEC-5f | P3 | src/NetCat.Network/TorConfiguration.cs:77 |**
`var node=JsonNode.Parse(File.ReadAllText(path))?["bridges"]?[transportKey]?.AsArray();`
| **Условия:** pt_config.json из архива lyrebird имеет inesperadoную форму: `bridges`→транспорт не массив (AsArray → InvalidOperationException) или элемент массива не строка (строка 79 `n?.GetValue<string>()` → InvalidOperationException); файл доверенный (подписанный inventory модуля), но форма не проверяется.
**Что сломается:** в BuildManaged (TorConfiguration.cs:51 — `? BundledBridges(module,"obfs4")`) исключение уходит без try; фильтр AllowedPtHosts (TorConfiguration.cs:93 — `when(error is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)`) InvalidOperationException не ловит; на входе TorService.cs:346 срабатывает catch-all (TorService.cs:518 — `catch(Exception error)`) и потребляет попыку восстановления с `errorClass=InvalidOperationException` вместо чистого «встроенные транспорты пусты» (BundledBridges иначе возвращает `[]` при отсутствующем файле, строка 76).
**Как опровергнуть:** если inventory архива гарантирует форму pt_config.json (массив строк) — ветвь недостижима.

**SEC-5g | P3 | src/NetCat.Network/PhysicalNetwork.cs:99-104 |**
`(a.GetAddressBytes()[0] & 0xfe) != 0xfc) // not ULA (fc00::/7)`
| **Условия:** адаптер перечисляет IPv4-mapped (`::ffff:a.b.c.d`) либо Teredo/6to4-адреса; у mapped первый байт 0 → `(0 & 0xfe) != 0xfc` истинно; IsIPv6Teredo/IsIPv6Native не проверяются; IsIPv6SiteLocal покрывает только fec0::/10.
**Что сломается:** HasGlobalUnicastIpv6 → true без реального глобального IPv6 → EvaluateUsableIpv6 (PhysicalNetwork.cs:113-117) → `UsableIpv6` в NetworkSnapshot (PhysicalNetwork.cs:191) → `ClientUseIPv6 1` в конфиге tor (TorConfiguration.cs:32 — `"ClientUseIPv6 "+(physical.HasIpv6DefaultRoute?"1":"0"`;注意: здесь то же поле) и v6-настройки sing-box без фактической v6-связности.
**Как опровергнуть:** если UnicastAddresses физическогоNIC никогда не содержит mapped/Teredo-адресов (подтвердить снимком Capture) — ветвь недостижима.

**SEC-5h | P3 | src/NetCat.Network/RouteTable.cs:136-137 |**
`int count = Marshal.ReadInt32(table);`
`var list = new List<RouteRow>(count);`
| **Условия:** count из таблицы GetIpForwardTable2 не согласован с выделением (повреждение памяти/ОС); соседний код проверяет count там, где есть ёмкость — DefaultRoutes.cs:45 (`if(count<0 || count>(capacity-4)/56) throw new IOException("Повреждена таблица маршрутов.");`), LocalListener.cs:53/80/114/148; здесь и в DefaultRoutes.HasIpv6DefaultRoute (DefaultRoutes.cs:16-19) comparing-ёмкости нет (GetIpForwardTable2 её не возвращает).
**Что сломается:** отрицательный count → ArgumentException, огромный → OutOfMemory, цикл по строкам (row+8..row+100 при rowSize=104) читает за пределами выделения → мусор или AccessViolation; всё перехватывается вызывающими (RouteTable.cs:103-106 → Error; RouteTable.cs:124-127 → пустой список; DefaultRoutes.cs:29 — `catch { return false; }`) → тихая деградация статуса маршрутов.
**Как опровергнуть:** если GetIpForwardTable2 всегда пишет count, равный числу строк в выделении — проверка чисто оборонительная и ничего не ломается.

**SEC-5i | P3 | src/NetCat.Network/RouterService.cs:860-866 |**
`var prior = JsonNode.Parse(await File.ReadAllTextAsync(active, ct))!;`
`["inbounds"] = prior["inbounds"]!.DeepClone(),`
| **Условия:** router.json повреждён/отредактирован/без `inbounds`; RefreshNetworkAsync вызывает BlockUnavailableNetworkAsync внутри `catch (InvalidOperationException)` (RouterService.cs:836-841), который покрывает только CaptureBinding (строка 835).
**Что сломается:** JsonException (строка 860), NRE (строка 864), исключения ValidateAsync (строка 868) и WaitPortAsync (строка 872) уходят из RefreshNetworkAsync как не-bool-исключения вместо контракта `Task<bool>`/`false` (строка 828); достижимость ограничена: вызывающих в src нет, только тесты (Beta1RuntimeTests.cs:100, 106) — мёртвый рантайм-путь.
**Как опровергнуть:** если у RefreshNetworkAsync появится src-вызывающий и router.json всегда содержит inbounds, либо метод будет удалён как мёртвый код — находка неприменима.

**SEC-5j | P3 | src/NetCat.Network/LocalListener.cs:161 |**
`[DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);`
| **Условия:** ни один DllImport пакета не пинится DefaultDllImportSearchPaths/KnownDLL: iphlpapi (LocalListener.cs:161-162, DefaultRoutes.cs:5-7, RouteTable.cs:52-56, SystemTunnelHealth.cs:11), ntdll/kernel32 (TorService.cs:906, 911; ProcessIdentity.cs:10; OwnedProcess.cs:102-113); загрузчик ищет каталог приложения раньше System32.
**Что сломается:** файл с именем импортируемой DLL рядом с exe (потенциально от апдейтера/модульной установки) затенит системную библиотеку; practically риск низкий — модули расpackовываются в подкаталоги `bin/<module>/`, а не в корень приложения.
**Как опровергнуть:** если установщик/апдейтер гарантирует отсутствие в корне приложения DLL с именами iphlpapi/ntdll/kernel32 — находка ложна.

## Не прочитано

**Назначенное, но не прочитанное:**
- Skill `sharp-edges`: references/lang-csharp.md, config-patterns.md, crypto-apis.md, auth-patterns.md — не загружены (находки от них не зависят; выводы опирались на собственный корпус категорий .NET: Environment.GetEnvironmentVariable, app.manifest, реестр PhysicalNetwork.cs:19-26).
- Skill `insecure-defaults`: корпус категорий не загружен; своп сделан вручную — кандидатов на fallback-секреты нет (TelegramWsSecret генерируется RandomNumberGenerator, TelegramService.cs:33; секреты OpenVpnSidecar — по ранее проверенному), debug-утечки закрыты ProcessHost.Redact (ZapretService.cs:340, RouterService.cs:652).

**Вне пакета (контекст, прочитано частично или не читалось):**
- TorConnectionDiagnostics.cs — строки 1-59, 140+ (прочитаны только 60-139).
- ProcessHost.cs — строки 1-79, 200+ (прочитаны 80-199).
- RuntimeCoordinator.cs — только 315-374.
- PrivateFiles.cs — только 1-19 (хвост обрезан).
- SettingsValidation.cs — только 1-48.
- Не читались вовсе: TorControlClient.cs, ZapretArguments.cs, ModuleIntegrity.cs, OpenVpnService.cs (только grep), MainViewModel.cs (только grep), Models.cs (только grep), GuardedDirectGateway.cs / GuardedVpnGateway.cs / CorporateDnsGuard / VpnEndpointCircuit / PortStartup / SingBoxConfig / FrontProxyRuntime (только точки вызова в grep).

**Внутри пакета:** пусто — все 18 файлов прочитаны целиком (включая TorService.cs 1-289, 425-494, 570-844 и ZapretService.cs 520-761 в более ранней сессии; в текущей сессии перепроверены цитируемые фрагменты дословно).