<!-- пакет SEC-3 · rev-security · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт SEC-3 (NetCat.Updater, 21 файл)

## Находки

**SEC-3a | P3 | src\NetCat.Updater\PublisherTrust.cs:21 |** `var data=new TrustData { Size=(uint)Marshal.SizeOf<TrustData>(),Ui=2,Choice=1,File=ptr,Flags=0x1000 };`
**Условия:** поле `Revocation` структуры TrustData (PublisherTrust.cs:13) никогда не выставляется → 0 = `WTD_REVOKE_NONE` (WinTrust.h:107); в `Flags=0x1000` нет ни одного бита `WTD_REVOCATION_CHECK_*` (WinTrust.h:144-147) — ревокация сертификата издателя не проверяется вообще, хотя PublisherCertificateTrust.cs:58-59 утверждает «Missing, expired, revoked or damaged signatures can never enroll a certificate».
**Сломается:** подпись отозванным сертификатом по-прежнему даёт `WinVerifyTrust==0`, и `IsTrusted`/`Enroll` её принимают — отзыв compromised-ключа не останавливает автообновление.
**Опровергнуть:** проверить, что закреплённый self-signed сертификат (Issuer==Subject — PublisherCertificateTrust.cs:41-42) не имеет CRL-точки и проверка ревокации вернула бы тот же статус — тогда ложная.

**SEC-3b | P3 | src\NetCat.Updater\PublisherTrust.cs:13 |** `[StructLayout(LayoutKind.Sequential)] private struct TrustData { public uint Size;public nint Policy,Sip;public uint Ui,Revocation,Choice;public nint File;public uint StateAction;public nint State,Url;public uint Flags,Context; }`
**Условия:** struct обрывается на `dwUIContext` (`Flags,Context`), но WINTRUST_DATA содержит ещё `pSignatureSettings` (WinTrust.h:157-163, WIN8+): `Marshal.SizeOf`=80 против `sizeof(WINTRUST_DATA)`=88, и `cbStruct=80` (строка 21) передаётся в WinVerifyTrust.
**Сломается:** работает только пока wintrust терпит укороченный cbStruct и не читает 8 байт за пределами AllocHGlobal-аллокации (PublisherTrust.cs:19); при более строгой версии — E_INVALIDARG или чтение мусорного указателя.
**Опровергнуть:** тестом убедиться, что `IsTrusted` возвращает 0 на подписанном EXE в целевой ОС (эмпирично обновления в проде работают) — тогда ложная.

**SEC-3c | P3 | src\NetCat.Updater\RecoveryChannel.cs:57 |** `catch (ArgumentException) { }`
**Условия:** поиск родителя на строках 53-55 при «оригинал уже вышел» может дать `InvalidOperationException` и `Win32Exception(6/87/1168)` — родственный `ApplyAuthenticatedJobAsync` глотает ровно эти три типа (PortableUpdate.cs:216-226, комментарий :223-224 «The original process exited during the lookup»), здесь же они не обработаны.
**Сломается:** восстановление обрывается сырым исключением (App.xaml.cs:48 — «обновление не выполнено»), журнал остаётся в фазе Applying; родственный путь в этой ситуации продолжил бы к `DurableUpdate.Recover` (RecoveryChannel.cs:62).
**Опровергнуть:** проверить, что `Process.GetProcessById`/`parent.StartTime` на уже вышедшем родителе бросают только ArgumentException — тогда асимметрия безвредна.

**SEC-3d | P3 | src\NetCat.Updater\PortableUpdate.cs:147-148 |** `if (job.Smoke) return ["--smoke"];` / `if (job.ResumeToken.Length == 0) return [];`
**Условия:** перезапуск после обновления/восстановления не наследует аргументы запуска исходного процесса: RestartArguments передаёт лишь smoke/resume-аргументы (PortableUpdate.cs:351), а RecoveryChannel.cs:66 перезапускает вообще без аргументов; между тем задача автозапуска стартует с `--autostart` (AutostartService.cs:23).
**Сломается:** у autostart-пользователя перезапуск получает `isAutostart=false` (App.xaml.cs:179-180), и сохранное HiddenToTray конвертируется в VisibleNormal (SettingsStore.cs:276) — после каждого обновления/восстановления появляется видимое окно вместо скрытого трей-окна.
**Опровергнуть:** убедиться, что видимое окно после обновления — намеренное поведение (перезапуск трактуется как ручной запуск) — тогда ложная.

**SEC-3e | P3 | src\NetCat.Updater\StagedExecutableTrustPolicy.cs:57-63 |** `var hashes =` … `.ToDictionary(` `path => Relative(root,path),` `HashFile,` `StringComparer.OrdinalIgnoreCase);`
**Условия:** payload sing-box получает `wintun.dll` через File.Copy (ModuleUpdater.cs:587-592), а в upstream-zip уже был файл, отличающийся лишь регистром (`Wintun.dll`): дедупликация PackageLimits.ExtractAsync (PackageLimits.cs:49,56) скопированный файл не видит, NTFS регистрочувствительна.
**Сломается:** `ToDictionary` бросает ArgumentException (английское сообщение без контекста) вместо InvalidDataException — принудительная установка sing-box падает непонятной ошибкой.
**Опровергнуть:** проверить, что zip'ы sagernet/sing-box не могут содержать регистровый вариант wintun.dll — тогда ложная.

**SEC-3f | P3 | src\NetCat.Updater\ModuleUpdater.cs:892 |** `var bytes=await client.GetByteArrayAsync($"https://raw.githubusercontent.com/Flowseal/tg-ws-proxy/{release.SourceTree}/{path}",ct);`
**Условия:** blob'ы Telegram качаются без лимита размера, тогда как все прочие загрузки ограничены (2 МБ/64 Б — SignedComponentUpdates.cs:34-35; 512 МБ — PackageLimits.cs:8); метр прогресса использует объявленный `item["size"]` (ModuleUpdater.cs:886), но ничто его не enforced.
**Сломается:** большой .py-_blob из дерева Flowseal целиком грузится в память; метка прогресса молча выходит за объявленную сумму.
**Опровергнуть:** проверить, что в дереве Flowseal/tg-ws-proxy не бывает .py-блобов крупнее лимита PackageLimits — тогда ложная.

**SEC-3g | P3 | src\NetCat.Updater\ZapretUpdatePreflight.cs:15 |** `using var file = File.OpenRead(Path.Combine(candidate, "bin", "WinDivert.dll"));`
**Условия:** подготовленный payload zapret без `bin\WinDivert.dll` (смена раскладки upstream; наличие winws.exe/winws2.exe проверяется в ModuleUpdater.cs:554-561, а WinDivert.dll — нет); вызывающий код ModuleUpdater.cs:1139 FileNotFoundException не ловит.
**Сломается:** пользователь видит сырое «файл не найден» вместо предназначенного `UnsupportedLibraryMessage` (ZapretUpdatePreflight.cs:8-9, используемого на :17).
**Опровергнуть:** проверить, что zip'ы Flowseal zapret всегда содержат bin\WinDivert.dll — тогда ложная.

**SEC-3h | P3 | src\NetCat.Updater\SignedComponentUpdates.cs:88-89 |** `"zapret" => File.Exists(Path.Combine(payload, "bin", "winws2.exe")) ? Path.Combine("bin", "winws2.exe") : File.Exists(Path.Combine(payload, "bin", "winws.exe")) ? Path.Combine("bin", "winws.exe") : "winws.exe",` и `"tg-ws-proxy" => "TgWsProxy_windows.exe",`
**Условия:** единственный вызов PrepareSignedComponentAsync отсечён `release.Key is "sing-box" or "xray" or "tor"` (ModuleUpdater.cs:507-510), а AuthorizeComponentAsync вызывается только для sing-box/xray (ModuleUpdater.cs:410-412; VersionedModuleUpdates.cs:334-343) и tor (TorUpdates.cs:19) — zapret/tg-ws-proxy в signed-путь не попадают никогда.
**Сломается:** мёртвые ветки binaryName/checkArgs: будущий вызывающий, маршрутизирующий zapret через signed-путь, молча изменит поведение; сейчас не ломает, но обманывает разработчика.
**Опровергнуть:** найти второй вызов PrepareSignedComponentAsync, принимающий zapret/tg-ws-proxy — тогда ложная.

**SEC-3i | P3 | src\NetCat.Updater\SignedComponentUpdates.cs:40-41 |** `catch(HttpRequestException e)when(e.StatusCode==System.Net.HttpStatusCode.NotFound)` / `{Log?.Invoke($"UPDATE_CHECK module={upstream.Key} result=blocked reason=publisher-manifest-unavailable");return upstream;}`
**Условия:** манифест/подпись компонента для версии отдают 404 — метод возвращает unsigned upstream-релиз.
**Сломается:** для tor нет спасения через forceUnreviewed (coreSelection — только sing-box/xray: ModuleUpdater.cs:435-436, 481-488), поэтому версия tor остаётся неustanовленной до появления манифеста, а ошибка установки (:503-504) менее конкретна, чем blocked-причина на проверке.
**Опровергнуть:** признать статус PublisherManifestRequired с повтором достаточным UX для tor — тогда ложная.

**SEC-3j | P3 | src\NetCat.Updater\UpdateChannel.cs:16 |** `private static string SecureRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"NetCat","updates");`
**Условия:** путь `CommonApplicationData\NetCat\updates` определён трижды: UpdateChannel.cs:16, UpdateCleanup.cs:7 и PortableUpdate.cs:61-62 (захардкожен); при этом `UpdateChannel.Stage` валидирует стейджи через `UpdateCleanup.ValidateStage` (UpdateChannel.cs:18 → UpdateCleanup.cs:10-12) против другой копии.
**Сломается:** при расхождении копий ValidateStage отвергнет каждый созданный стейдж — «Обновление находится вне защищённого хранилища» на каждом обновлении.
**Опровергнуть:** проверить, что три определения закреплены единым источником или тестом — тогда ложная.

## Проверено, находок не дало

- `PublisherCertificateTrust.OpenOwned` (PublisherCertificateTrust.cs:130-145): `X509Store(IntPtr)` дублирует хэндл (`StorePal.FromHandle` → `CertDuplicateStore`, runtime v9.0.0 StorePal.Windows.cs), поэтому `CertCloseStore(handle,0)` в finally закрывает оригинал — без double-close и без утечки; `(nint)13` = `CERT_STORE_PROV_SYSTEM_REGISTRY_W` (wincrypt.h).
- `UpdateChannel.ReceiveAndApplyAsync` (UpdateChannel.cs:50-81): pipe-auth fail-closed — `CurrentUserOnly`, 1 инстанс, дедлайн 15 с, PID клиента == PID запущенного хелпера (:44-45), TokenElevation отправителя (:61, класс 20 по winnt.h), хэш main-exe == хэш хелпера (:63), все поля job против фактов родителя (UpdatePeer.cs:16-26); `job.Smoke` через pipe отвергается (UpdatePeer.cs:20), smoke-ветки в PortableUpdate.cs:147,345-366 недостижимы, кроме тестов.
- StagedExecutableTrustPolicy: TOCTOU закрыт — AcquireLease (StagedExecutableTrustPolicy.cs:113-181) пересчитывает хэши и сверяет набор, держит FileShare.Read-хендлы на всё время жизни процесса; ProcessHost берёт lease до запуска.
- PackageLimits.ExtractAsync (PackageLimits.cs:41-72): zip-slip через SafePath на каждый entry, дедуп OrdinalIgnoreCase, лимиты размера/числа, симлинк-отсев (:57); хелпер в стейдже — копия текущего exe (PortableUpdate.cs:88), поэтому HelperHash совместим.
- PID-reuse в ApplyAuthenticatedJobAsync: `originalProcessGone=true` безусловно (PortableUpdate.cs:210), но proof-файл с ResumeIdentity требуется даже при пустом parentExitCode (:137-143, 228-230) — fail-closed сохранён.
- IsNewer prerelease-сравнение (ModuleUpdater.cs:252) соответствует semver (числовой идентификатор < алфавитного); TorBundleTrust/Acquire (TorBundleTrust.cs:38-63) — пины хэшей и lease корректны.

## Назначено, но не прочитано

- Skill `sharp-edges`: references/lang-csharp.md, references/config-patterns.md, references/crypto-apis.md, references/auth-patterns.md — не загружались в этой сессии (загружен только `insecure-defaults`).
- `src\NetCat.Engine\ReviewedPackageHistory.cs` — существует, не читался (связан с историей версий VersionedModuleUpdates).
- Встроенные ресурсы `PublisherCertificate.cer`, `ReleasePublicKey.hex` — бинарный/ключ, не читались.
- `MainViewModel.cs` — только фрагменты (860-919, 1176-1250), файл целиком не читался.
- `WinDivertDriverCleanup.cs` — только grep (KnownLibraryHashes/IsKnownLibraryHash :23-30,87), целиком не читался.
- `tests\NetCat.Tests\*` — только grep (PublisherCertificateTests.cs, CertificateResourceTests.cs), целиком не читались.
- `Geodata.cs`, `SingBoxConfig.cs`, `ProfileImporter.cs` —referenced из пакета (ModuleUpdater.cs:597-598,623; SignedComponentUpdates.cs:109-112), вне 21 файла, не читались.
- Секреты по правилу: configs.txt, gateway.json, *.ovpn, ключи, .env, artifacts/ — не читались.