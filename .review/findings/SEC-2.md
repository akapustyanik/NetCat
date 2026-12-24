<!-- пакет SEC-2 · rev-security · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт rev-security — пакет SEC-2 (`src\NetCat.Engine\`, 25 файлов + встроенные ресурсы)

Ревью 2026-12-11, HEAD `b435190f` + рабочее дерево. P0/P1 нет. Формат: `ID | P | файл:строки | цитата | условия | что сломается | как опровергнуть`.

---

`SEC-2a | P2 | src\NetCat.Engine\OwnedProcess.cs:86 (доп.: ProcessHost.cs:134,158,190-194,235)`
Цитата (OwnedProcess.cs:86):
`try { return new StreamReader(new FileStream(copy,FileAccess.Read,4096,false),Encoding.UTF8,true); } catch { copy.Dispose(); throw; }`
Условия: дочерний процесс пишет в stdout/stderr байт вне UTF-8 — консольные кодовые страницы cp866/cp1251 (локализованные ошибки PowerShell при `-EncodedCommand`, traceback Python с кириллическим путём, любой C-инструмент с ANSI-кодовой страницей); `Encoding.UTF8` — строгий декодер (throwOnInvalidBytes=true), а `Read` (ProcessHost.cs:126-157) не имеет ни одного catch вокруг `reader.ReadAsync`.
Что сломается: DecoderFallbackException убивает задачу Read → `readers` (WhenAll, строка 158) faulted → StopAsync (192-193) и RunAsync (235) ловят только TimeoutException, поэтому DecoderFallbackException проскакивает наружу: StopAsync бросается уже после убийства процесса (ZapretService.cs:420-422 — `DeleteOwnerRecord(); ReleaseLease()` в той же строке пропускаются), RunAsync никогда не возвращ `(code, output)` даже при исправных строках до битого байта; кроме того, никто не drains pipe — дочерний процесс блокируется при заполнении буфера и висит до kill.
Как опровергнуть: подтвердить, что все дочерние процессы пишут в перенаправленные потоки только ASCII/UTF-8 (OutputEncoding/UTF-8 mode во всех путях запуска), либо что вызывающие StopAsync/RunAsync ловят DecoderFallbackException.

---

`SEC-2b | P2 | src\NetCat.Engine\ProfileImporter.cs:355 (доп.: 245-252, 278)`
Цитата (ProfileImporter.cs:355):
`output.AddRange(["route-nopull", "route-noexec", "pull-filter ignore \"route \"", "pull-filter ignore redirect-gateway", "pull-filter ignore block-outside-dns", "pull-filter ignore \"dns \"", "pull-filter ignore \"dhcp-option \"", "script-security 1", "windows-driver wintun", "dev-node NetCat-OpenVPN"]);`
Условия: `Allowed` (245-252; строка 250: `"verb mute mute-replay-warnings replay-window pull route-nopull route-noexec redirect-gateway redirect-private " +`) содержит `pull`, но не `pull-filter`; `Validate` (278) отклоняет неизвестные директивы; `Prepare` (348) валидирует raw-конфиг и затем сама добавляет `pull-filter`; выход Prepare не валидируется нигде (OpenVpnService.cs:121 валидирует `profile.OpenVpnConfig`, :175 использует выход Prepare без Validate).
Что сломается: исходный .ovpn провайдера с `pull-filter` (штатная директива OpenVPN 2.x; сам openvpn.exe её поддерживает — Candidate20OpenVpnModuleTests.cs:20) отклоняется при импорте с «Не поддерживается директива OpenVPN: pull-filter» — привилегированная граница (комментарий 244) отвергает то, что тот же класс генерирует для привилегированного ребёнка; тесты фиксируют только выход Prepare (Candidate19:22, Candidate22:123-125), но не вход с pull-filter.
Как опровергнуть: подтвердить, что ни один из поддерживаемых провайдерских .ovpn не содержит `pull-filter` и отсутствие в `Allowed` намеренно (тогда сбой косметический).

---

`SEC-2c | P3 | src\NetCat.Engine\PackageStagingValidator.cs:162 (доп.: 59, 226, 84, 155)`
Цитата (PackageStagingValidator.cs:162):
`var isApprovedComponent = approved.Count == 0 || approved.Contains(relativePath);`
Условия: `LoadApprovedComponents` возвращает пустой HashSet (59: `return new HashSet<string>(StringComparer.OrdinalIgnoreCase);`) — встроенный ресурс `NetCat.PackageComponentAllowlist` отсутствует/пуст и probe-файлы не найдены (установленная раскладка, чужой CWD; csproj LogicalName есть, но ветка пустого набора — последний ресорт).
Что сломается: fail-open — проверка №5 пропускает любой файл, `BuildTrustedAllowlist` (226: `if (approved.Count > 0 && !approved.Contains(normalized) ...)`) пропускает манифест с произвольными файлами; дополнительно `""` в `AllowedExtensions` (84) обнуляет проверку файлов без расширения (155 — условие коротко замыкается, `AllowedExtensionlessFiles` фактически мёртв); валидатор молча деградирует до root-файлов и reparse-проверок; единственный вызывающий — ReleaseTool (Program.cs:67-68), т.е. теряется гарантия release-пакета.
Как опровергнуть: подтвердить, что ресурс всегда резолвится и список непуст во всех конфигурациях сборки (тогда ветка `Count == 0` недостижима).

---

`SEC-2d | P3 | src\NetCat.Engine\ProfileIdentity.cs:36`
Цитата (ProfileIdentity.cs:36):
`if(profile.IsOpenVpn) return "openvpn|"+Hash(string.Join("\n",profile.OpenVpnConfig.Replace("\r", "").Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0 && !l.StartsWith('#') && !l.StartsWith(';')))+"|"+profile.Username+"|"+profile.Password);`
Условия: OpenVPN-профиль в подписке; ключ сохраняется как `SubscriptionItemId` (SubscriptionMerge.cs:177 `stable = ... key`, 188 `incoming.SubscriptionItemId = stable`), свойство персистентно (Models.cs:56 — обычное свойство без JsonIgnore, в отличие от 59/64).
Что сломается: пароль OpenVPN попадает в settings.json открытым текстом в поле-идентификатор — третья копия секрета (рядом с `Password`, строка 54) и в отличие от остальных протоколов, где credentials свёрнуты в SHA256 (`CredentialHash`, ProfileIdentity.cs:19-33); любой потребитель SubscriptionItemId (диагностика, экспорт, UI) видит пароль.
Как опровергнуть: подтвердить, что SubscriptionItemId не персистентен или пересчитывается без открытого ключа при загрузке.

---

`SEC-2e | P3 | src\NetCat.Engine\ProfileIdentity.cs:36`
Цитата (ProfileIdentity.cs:36): та же строка, что в SEC-2d — `"openvpn|"+Hash(...)+"|"+profile.Username+"|"+profile.Password`.
Условия: `Username` или `Password` содержит символ `|` (auth-user-pass из .ovpn-bundle; запрещающей валидации в ProfileImporter/OpenVpnBundle не найдено).
Что сломается: неэкранированный join даёт коллизию ключей — `(user="a|b", pass="c")` и `(user="a", pass="b|c")` дают одинаковый ключ → дедупликация подписки (SubscriptionMerge.cs:178 `if (!seen.Add(stable))`, 60-70 NormalizeSources) считает разные профили идентичными и удаляет один; не-OpenVPN-ключ (строка 45) от такой двусмысленности защищёнhost/порт/протокол `|` не содержат.
Как опровергнуть: подтвердить, что `|` не может встретиться в учётных данных OpenVPN (валидация импорта или OpenVpnBundle.Read).

---

`SEC-2f | P3 | src\NetCat.Engine\ProfileImporter.cs:141`
Цитата (ProfileImporter.cs:141):
`var obj = new JsonObject { ["type"] = type, ["server"] = u.Host, ["server_port"] = u.Port > 0 ? u.Port : 443 };`
Условия: ссылка без явного порта — `Uri.Port == -1`: `vless://uuid@host?security=tls`, `ss://…@host`, `hy2://host` (Uri допускает такие ссылки).
Что сломается: тихий fallback на 443 — для shadowsocks (обычный 8388) и прочих протоколов профиль молча уходит не на тот порт без ошибки; небезопасное значение по умолчанию (подстановка вместо отклонения), пользователь видит «рабочий», но неверный профиль.
Как опровергнуть: подтвердить, что спецификация ссылок подписки/импорта требует порт во всех supported-схемах (тогда -1 недостижим).

---

`SEC-2g | P3 | src\NetCat.Engine\SubscriptionDocument.cs:120`
Цитата (SubscriptionDocument.cs:120):
`if (p["alpn"] is JsonArray alpn) tls["alpn"] = alpn.DeepClone();`
Условия: Clash-YAML с `alpn` скаляром (`alpn: h3`) — YamlDotNet-путь `ToJson/Scalar` (87-99) создаёт JsonValue, не JsonArray; `alpn` присутствует в allowed-наборе (106), поэтому прокси проходит fail-closed проверку неизвестных ключей (107) и не отклоняется.
Что сломается: ALPN теряется молча — TLS-хендшейф не предлагает подсказку протокола; противоречит собственному намерению fail-closed (комментарий 105 «never silently lose obfs»: obfs отклоняется на 147-151, а alpn-скаляр тихо выбрасывается).
Как опровергнуть: подтвердить, что провайдеры всегда выводят alpn последовательностью, либо что выше стоит нормализация скаляра в массив.

---

`SEC-2h | P3 | src\NetCat.Engine\WinDivertDriverCleanup.cs:115`
Цитата (WinDivertDriverCleanup.cs:115):
`if (address[9] == 8) clients.Add(BitConverter.ToInt32(address, 24));`
Условия: REFLECT-снимок драйвера содержит OPEN-события уже закрытых хэндлов — код учитывает только `WINDIVERT_EVENT_REFLECT_OPEN` (8) и игнорирует REFLECT_CLOSE; сценарий: процесс открыл и закрыл хэндл WinDivert до очистки (умерший winws, зонд), событие осталось в буфере драйвера.
Что сломается: мёртвый PID (или переиспользованный не связанным процессом) считается владельцем → `InUse` вместо `Removed` → служба драйвера не удаляется никогда; тесты мокают платформу (WinDivertCleanupTests.cs:8-17), семантика реального драйвера не покрыта.
Как опровергнуть: подтвердить по драйверу WinDivert 2.x (reflect_contexts), что снимок содержит только atualmente открытые хэндлы, — тогда OPEN закрытых не доходит до reader'а.

---

`SEC-2i | P3 | src\NetCat.Engine\RuntimeTrustReceipt.cs:65`
Цитата (RuntimeTrustReceipt.cs:65):
`finally { if (File.Exists(temporary)) File.Delete(temporary); }`
Условия: основная операция (запись 60 / Flush 61 / Move 63) бросила, и `File.Delete` временного файла тоже бросает (антивирусныйлок, том только для чтения).
Что сломается: исключение удаления маскирует исходное — вызывающие `UpstreamRuntimeTrust.Write` (212) и `UserApprovedCoreTrust.Write` (218) получают неверную ошибку вместо «подпись/состав не прошли».
Как опровергнуть: подтвердить, что временный файл в папке модулей всегда удалим в этот момент (нет внешнего держателя/антиivirus-карантина).

---

## Проверено и не стало находкой

- P/Invoke: `JOBOBJECT_BASIC_PROCESS_ID_LIST` — offset'ы ProcessHost.JobMembers (ProcessHost.cs:63-66) верны; `PROC_THREAD_ATTRIBUTE_JOB_LIST=0x2000D`, `HANDLE_LIST=0x20002` (OwnedProcess.cs:58) верны (сверено с winbase.h/windows-sys); `WINDIVERT_ADDRESS` — Event@9, Reflect.ProcessId@24, sizeof=80 (WinDivertDriverCleanup.cs:106-115) верны; `LoadLibraryEx(…, 0x100|0x800)` = DLL_LOAD_DIR|SYSTEM_DIR (строка 88) допустим; marshalling `StartupEx/Startup/ServiceConfig/ServiceStatus` (OwnedProcess.cs:98-101, WinDivertDriverCleanup.cs:165-166) совпадает с раскладкой x64.
- Доверие: `RequireAdministratorControl` покрывает все receipt-чтения (RuntimeTrustReceipt.cs:33); non-elevated пропуск ACL — by design (комментарии 8-10); `ComponentTrust.Verify` — Ed25519, лимиты 2MB/64B/32B/≤1024 файлов, zip-slip через SafeRelative (ComponentManifest.cs:23,43-45); публичный ключ 32 байта; `tor-official.json` входит в подписанный состав (ComponentManifest.cs:38); lease-хэндлы держатся на время хеширования во всех Acquire-путях (ModuleIntegrity.cs:82, ReviewedRuntimeTrust.cs:66, UpstreamRuntimeTrust.cs:366, UserApprovedCoreTrust.cs:370); `RefreshAfterVerifiedDependencyUpdate` самокорректируется через Acquire сразу после (ModuleUpdater.cs:811-820); `FrontProxyConfig.cs:35` `IPAddress.Parse` безопасен (Validate:53 + IsLoopback через TryParse); `GeodataCache` — stat→parse→restat→retry, fail-closed; `TorBundleTrust.ProcessPaths` — запуск tor.exe всё равно покрыт lease через ProcessHost (ProcessHost.cs:90); `ZapretArguments` hostlist ограничен пересечением с ≤41 доменом ServiceDomains (Models.cs:226-232), пути `%LISTS%` абсолютные (ZapretArguments.cs:43-50); `SubscriptionMerge` — удаления только при `CompleteSnapshot && rejected==0` (205).
- Зависимости: BouncyCastle 2.6.2, YamlDotNet 16.3.0 — версии подтверждены в NetCat.Engine.csproj; API-использование (Ed25519Signer, Parser-события) — стабильный API компилируемого кода, по-версионно не сверялось.
- Insecure defaults: TelegramWsSecret — случайный, не fallback-константа (TelegramService.cs:33); sing-box log level warn (SingBoxConfig.cs:292); Redact скрывает секреты в выводе (ProcessHost.cs:239-246); локальные inbound на 127.0.0.1 (SingBoxConfig.cs:228).

## Назначено, но не прочитано

- Из 25 файлов Engine — прочитано всё; за сессию дочитаны хвосты `TrustedRuntimes.json` (L51-466) и `PackageComponentAllowlist.json` (L1-544), `SubscriptionDocument.cs` (L154-155), `SingBoxConfig.cs` (L185-305), `ComponentManifest.cs`, `ReviewedRuntimeTrust.cs`, `UpstreamRuntimeTrust.cs`, `UserApprovedCoreTrust.cs`, `ModuleIntegrity.cs`, `RuntimeTrustReceipt.cs`, `WinDivertDriverCleanup.cs`, `PackageStagingValidator.cs`, `ProfileIdentity.cs`, `SubscriptionMerge.cs` — полностью.
- Соседи (не были в списке пакета, читаны фрагментами по необходимости, полнота не гарантирована): `NetCat.Network\OpenVpnService.cs` (140-219 + grep), `ZapretService.cs` (300-409 + grep), `TelegramService.cs` (25-81), `SystemTrafficProbeWorker.cs` (1-70, хвост обрезан), `ModuleUpdater.cs` (620-744, 795-859, 920-1049), `FrontProxySettings.cs` (40-73), `ProfileSecurity.cs` (1-49, хвост обрезан), `Models.cs` (44-65, 219-235), `NetCat.Engine.csproj` (grep), тесты `ProcessHostStopAsyncTests.cs`, `WinDivertCleanupTests.cs` (фрагменты), `ReleaseTool\Program.cs` (только grep 50-78).
- Внешняя сверка (web): WinDivert 2.x константы/семантика REFLECT (буферная семантика CLOSE-событий осталась открытой вопросом — см. опровержение SEC-2h), LoadLibraryEx-флаги, PROC_THREAD_ATTRIBUTE-идентификаторы.