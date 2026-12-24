<!-- пакет UPD-1 · rev-updates · 2026-12-11 · completed · дословно из отчёта субагента -->

P0/P1 — не найдено (журналы `DurableUpdate` и `ComponentInstallJournal` выдерживают краш между операциями; откат модулей симметричен через `.previous`).

---

**UPD-1a | P2 | src\NetCat.Updater\PortableUpdate.cs:204-205, 384-385**
Цитата:
```
                    await parent.WaitForExitAsync()
                        .WaitAsync(TimeSpan.FromSeconds(90));
```
```
                    : "Обновление отменено. Безопасность " +
                      "автоматического перезапуска не подтверждена.",
```
Условия: родитель (NetCat.exe) не завершается за 90 с после handshake «ready» — медленный `StopForShutdownAsync`/`Telegram.StopAsync`, зависший компонент, модальный диалог. `TimeoutException` не перехватывается внутренними catch (PortableUpdate.cs:212-226 ловят только ArgumentException/InvalidOperationException/Win32Exception) ⇒ внешний catch ⇒ `originalProcessGone=false` ⇒ ни `Recover`, ни перезапуска (строки 300-315, 329).
Что сломается: упало на шаге «ожидание выхода родителя» ⇒ хелпер отменяет обновление, родитель позже завершается, приложение остаётся закрытым, автоперезапуска нет; повтор — только из UI/планировщика; stage остаётся до `RetainRecent` (7 дней).
Как опровергнуть: тест, где выход родителя укладывается в 90 с всегда, или доказательство, что `StopForExitAsync` ограничен изнутри (<90 с).

---

**UPD-1b | P2 | src\NetCat.Updater\UpdateJournal.cs:63-64; src\NetCat.Updater\PortableUpdate.cs:389-390**
Цитата:
```
            PackageManifest? previous=null; var previousPath=PortableUpdate.SafePath(root,PortableUpdate.ManifestPath);
            if(File.Exists(previousPath)) previous=JsonSerializer.Deserialize<PackageManifest>(File.ReadAllText(previousPath),JsonSettings.Options);
```
```
    public static void ApplyFiles(string root,string payload,List<PackageComponent> plan,Dictionary<string,string> versions,
        Action<int,UpdatePhase>? afterMutation=null,string? stage=null) => DurableUpdate.Apply(root,payload,plan,versions,afterMutation,stage);
```
Условия: `ExtraFiles` подписанного манифеста (README.md, THIRD_PARTY_NOTICES.md, RELEASE_NOTES.md, NetCat-Publisher.cer, metadata/release-manifest.json/.sig, modules/modules.lock.json — ReleaseTool\Program.cs:73-82, Pack-Portable.ps1:17-29) проверяются (`ReleaseTrust.VerifyPayloadAsync`, ReleaseTrust.cs:68-78), но `Apply` копирует только файлы компонентов плана, ownership-receipt'ы и installed.json — ExtraFiles в корень не попадают никогда.
Что сломается: падение на шаге «применение пакета» ⇒ (1) `previous` в UpdateJournal.cs:63-64 — мёртвая ветка: корневой release-manifest.json пишет только ручная развёртка папки, автообновление его не создаёт и не обновляет; (2) первая пакетная установка поверх бандла без `metadata/components/*.json` ⇒ `old=null` ⇒ старые файлы компонента не удаляются, receipt пишется только из манифеста, осиротевшие файлы остаются навсегда; (3) README/RELEASE_NOTES/.cer/modules.lock.json в корне стареют навсегда.
Как опровергнуть: найденный писатель корневого `metadata/release-manifest.json` в автопотоке или применение ExtraFiles в `Apply`/`ApplyFiles` (grep по src даёт только чтение).

---

**UPD-1c | P2 | src\NetCat.Updater\UpdateJournal.cs:99**
Цитата:
```
    if(journal.Schema!=1 || !string.Equals(Canonical(journal.Root),root,StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(journal.UpdateId,"N",out _) || !Enum.IsDefined(journal.Phase)) throw new InvalidDataException("Некорректный журнал обновления.");
```
Условия: незавершённый журнал (краш в фазе Applying) + перенос/переименование папки NetCat (portable-сценарий, смена буквы диска) ⇒ `journal.Root` ≠ новый root ⇒ `Read` бросает на каждом входе: App.xaml.cs:74 и `ValidateRecoveryJob` → `DurableUpdate.Read` (RecoveryChannel.cs:15).
Что сломается: падение на шаге «чтение журнала при старте» ⇒ «NetCat — ошибка запуска» (App.xaml.cs:266) ⇒ Shutdown(1); приложение не стартует, автопочинки нет — пока `metadata/update-journal.json` не удалён вручную; потеря запуска (критерий P0 не дотягивает — чинится руками).
Как опровергнуть: доказательство, что папка никогда не переносится, или что журнал гарантированно очищается до переноса.

---

**UPD-1d | P2 | src\NetCat.Updater\ModuleUpdater.cs:1295-1303; src\NetCat.Updater\ComponentInstallJournal.cs:63**
Цитата:
```
            Directory.Move(
                target,
                swap);

            targetMoved=true;

            Directory.Move(
                backup,
                target);
```
```
    if(!Matches(backup,record.Previous))throw new IOException("Backup компонента изменён; автоматический откат остановлен.");
```
Условия: журнал `.transactions/<key>.json` в состоянии pending (краш между `Begin` и `Commit` либо упавший inline-Recover, ModuleUpdater.cs:1171) + пользовательский `Rollback(key)` до успешного восстановления: swap меняет target↔backup, а журнал по-прежнему ждёт backup=Previous, target=Next ⇒ следующий `Recover` (и при каждом старте через `RecoverInterruptedInstalls`, App.xaml.cs:87-90) бросает.
Что сломается: падение на шаге «откат компонента» ⇒ файл журнала никогда не удаляется (единственные удалители — `Commit`/успешный `Recover`) ⇒ `EnsureNoPending` (ModuleUpdater.cs:1136) блокирует все последующие установки этого компонента: «Незавершённая установка требует восстановления перед новым обновлением» — ключ застревает без автопочинки.
Как опровергнуть: `Rollback`, согласующий/удаляющий журнал, или сценарий, где pending-журнал всегда успевает восстановиться до Rollback.

---

**UPD-1e | P2 | src\NetCat.UI\App.xaml.cs:76-81; src\NetCat.Updater\UpdateChannel.cs:39; src\NetCat.Updater\UpdateJournal.cs:112-114**
Цитата:
```
                if(restoredExecutable)
                {
                    var recoveryJob = await NetCat.Updater.UpdateChannel.PrepareRecoveryAsync(AppContext.BaseDirectory);
                    await NetCat.Updater.UpdateChannel.LaunchAsync(recoveryJob);
                    Shutdown();return;
                }
```
```
    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
```
Условия: журнал Applying + операция NetCat.exe ⇒ вся ветка восстановления идёт только через внешнего помощника; `LaunchAsync`/`PrepareRecoveryAsync` бросают (15-секундный дедлайн pipe, `AcquireRestart` на недоверенной подписи backup — PublisherTrust.cs:28-29, занятый stage-lease) ⇒ OnStartup catch (App.xaml.cs:266) ⇒ Shutdown(1); inline-восстановление недостижимо, т.к. `Recover` сам бросает IOException, когда процесс = root\NetCat.exe (UpdateJournal.cs:112-114).
Что сломается: падение на шаге «запуск recovery-помощника» ⇒ приложение не стартует и при повторяющейся причине (истёкшая/недоверенная подпись backup-EXE, вечный AV-скан помощника) — цикл «ошибка запуска» на каждом старте, журнал остаётся.
Как опровергнуть: гарантия запуска помощника <15 с и доверенности backup-подписи, либо тест-искусство именно этой ветки старта.

---

**UPD-1f | P3 | src\NetCat.Updater\UpdateJournal.cs:154-158**
Цитата:
```
    private static void Cleanup(UpdateJournal journal)
    {
        journal=journal with {Phase=UpdatePhase.CleanupPending}; Save(journal);
        foreach(var op in journal.Operations) File.Delete(PortableUpdate.SafePath(journal.Root,op.Target+".netcat-new"));
        DeleteTree(journal.Root,BackupPath(journal));
```
Условия: успешный `Apply` ⇒ `TryCleanup` (UpdateJournal.cs:93) выполняется, пока хелпер держит stage-lease ⇒ `DeleteTree(rollback)` срабатывает безусловно (строка 158), до проверки stage (строка 163).
Что сломается: после успешного коммита старый NetCat.exe/старые файлы удалены немедленно ⇒ окно «отмены обновления приложения» ≈ 0: OldVersions и журнал живут, а файлы отката уже нет — асимметрия с модулями, где `Rollback(key)` доступен пользователю после коммита. Для отката приложения остаётся только crash-режим (Prepared/Applying).
Как опровергнуть: команда/UI, читающие `metadata/rollback/<updateId>` после успешного коммита, или сохранение backup-дерева до удаления stage.

---

**UPD-1g | P3 | src\NetCat.Updater\ModuleUpdater.cs:1223**
Цитата:
```
        File.WriteAllText(installedManifest,manifestNode.ToJsonString(JsonSettings.Options));
```
Условия: запись `metadata/installed.json` неатомарна, тогда как receipt в том же методе пишется через temp+move (строки 1194, 1212), а `DurableUpdate.Write` — через `.netcat-new`+`File.Move` (UpdateJournal.cs:24-27); краш/убийство процесса между усечением и записью ⇒ обрезанный JSON.
Что сломается: `JsonNode.Parse` бросает ⇒ весь `InstalledVersion` в catch ⇒ «Не установлен» (ModuleUpdater.cs:270) для всех ключей ⇒ все компоненты выглядят обновляемыми, а `Plan`/журнал получают мусорные old-версии, пока не сработает следующий `RecordOwnership`/`Apply`.
Как опровергнуть: обёртка атомарной записи для installed.json или тест, переживающий краш в момент записи.

---

**UPD-1h | P3 | src\NetCat.Updater\ModuleUpdater.cs:703-707 (ср. 1158)**
Цитата:
```
            if (prepareOnly) { await StagePayloadAsync(release,payload,ct,selectedVersion); return; }
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            if (Directory.Exists(target)) { Directory.Move(target, backup); moved = true; }
            Directory.Move(payload, target);
```
Условия: generic-путь (zapret без подписанного пакета, geoip, geosite, forceUnreviewed sing-box/xray), `InstallSignedWindowsModuleAsync` (openvpn/wintun, строки 754-757) и `InstallTelegramAsync` (tg-ws-proxy, строки 924-926) не вызывают `RecordOwnership` — в отличие от `InstallPreparedCoreAsync` (строка 1158 и откат 1170).
Что сломается: установка модуля ⇒ `metadata/components/<key>.json` и синхронизация installed.json (комментарий-назначение на строках 1213-1215) для этих ключей не обновляются ⇒ владение в `DurableUpdate.Apply` (UpdateJournal.cs:68-75) опирается на устаревший/отсутствующий receipt: файлы более новой ручной установки могут остаться вне receipt и не удаляться последующими пакетами; installed.json расходится с живым состоянием (маскируется приоритетом netcat-source.json, ModuleUpdater.cs:264-266).
Как опровергнуть: вызов `RecordOwnership` в этих трёх путях либо доказательство, что receipt этих ключей всегда пишется только `Apply`.

---

**UPD-1i | P3 | src\NetCat.Updater\UpdateJournal.cs:44-45**
Цитата:
```
        var backup=PortableUpdate.SafePath(root,BackupPath(journal)); Directory.CreateDirectory(backup);
        Save(journal); int count=0; bool committed=false;
```
Условия: краш между `CreateDirectory(backup)` и завершением `Save(journal)` ⇒ пустой каталог `metadata/rollback/<guid>` без журнала; `Recover` при пустом журнале — `Read`→null→return (UpdateJournal.cs:107), `RetainRecent` трогает только stage (UpdateCleanup.cs:32).
Что сломается: падение на шаге «создание каталога отката» ⇒ осиротевший каталог накапливается (по одному на неудачную попытку Apply) и не удаляется никогда.
Как опровергнуть: очистка сиротских `metadata/rollback/*` без журнала в любом из потоков старта.

---

**UPD-1j | P3 | src\NetCat.Updater\UpdateJournal.cs:85-92**
Цитата:
```
        catch(Exception error) when(error is not SimulatedUpdateCrash)
        {
            Recover(root);
            // Recovery preserves a durable commit. A later diagnostic/callback
            // failure must not report old versions while the files are new.
            versions.Clear(); foreach(var pair in committed ? nextVersions : oldVersions) versions[pair.Key]=pair.Value;
            throw;
        }
```
Условия: исключение внутри `Apply` + `Recover(root)` тоже бросает (например, «Повреждена резервная копия обновления.» строка 118; или FileNotFoundException на пропавшем backup-файле) ⇒ исключение Recover замещает исходное, `versions` не синхронизируются.
Что сломается: падение на шаге «откат после сбоя» ⇒ первопричина (полый диск, занятый файл, AV) теряется для диагностики: вызывающий видит только ошибку восстановления; в `ApplyAuthenticatedJobAsync` она уходит в AggregateException (PortableUpdate.cs:309-313) как recoveryError, а исходная `error` — только если Recover не бросил.
Как опровергнуть: обёртывание Recover-исключения внутрь AggregateException с исходным `error`.

---

**UPD-1k | P3 | src\NetCat.Updater\PortableUpdate.cs:286-291 (и 317-321)**
Цитата:
```
            await TryWriteUpdateStatusAsync(
                Path.Combine(meta, "last-update.txt"),
                "Обновлено: " +
                string.Join(
                    ", ",
                    plan.Select(c => c.Key + " " + c.Version)));
```
Условия: любой исход обновления пишет результат в `metadata/last-update.txt`; grep по всему src и scripts не нашёл ни одного читателя этого файла.
Что сломается: единственное персистентное свидетельство результата («Обновлено: …» / «Обновление отменено: …») не видно ни UI, ни скриптам приёмки — видимость незавершённого/неудавшегося обновления для пользователя rests только на UpdateStatus в памяти и MessageBox хелпера.
Как опровергнуть: читатель `last-update.txt` (UI-привязка, скрипт приёмки или тест).

---

**UPD-1l | P3 | src\NetCat.Updater\UpdateJournal.cs:159-161**
Цитата:
```
        try {File.Delete(PortableUpdate.SafePath(journal.Root,"NetCat.exe.netcat-displaced"));}
        catch(IOException) {return;}
        catch(UnauthorizedAccessException) {return;}
```
Условия: `NetCat.exe.netcat-displaced` в src больше не пишется — единственное другое упоминание: проверка существования в tests\NetCat.RecoveryProbe\Program.cs:15; ранний `return` при ошибке удаления пропускает удаление stage и журнала.
Что сломается: мёртвая ветка Cleanup: если бы писатель нашёлся и файл был бы занят, удаление stage и журнала отложились бы молча; сейчас ветка недостижима, а displaced-флаг RecoveryProbe всегда false.
Как опровергнуть: писатель `NetCat.exe.netcat-displaced` в src или тесте.

---

## Назначено, но не прочитано

Прочитано полностью (пакет UPD-1, все 21): ComponentInstallJournal.cs, ModuleUpdater.cs, ModuleUpdater.Progress.cs, PackageLimits.cs, PortableUpdate.cs, ProxyHttpClientPool.cs, PublisherCertificateTrust.cs, PublisherTrust.cs, RecoveryChannel.cs, ReleaseTrust.cs, SignedComponentUpdates.cs, StagedExecutableTrustPolicy.cs, TorUpdates.cs, UpdateChannel.cs, UpdateCleanup.cs, UpdateJournal.cs, UpdatePeer.cs, UpdateProgress.cs, VersionedModuleUpdates.cs, ZapretUpdatePreflight.cs, AssemblyInfo.cs.

Контекст (прочитано как опора): .review/coverage.md, .review/audit-context/MAP.md, App.xaml.cs (целиком), ApplicationUpdateResumeStore.cs, ApplicationUpdateHandoff.cs, MainViewModel.cs (фрагменты 1176-1220, 1350-1409, 1815-1844), MainWindow.xaml.cs (только строка 716), ReleaseTool\Program.cs (строки 55-110), PackageStagingValidator.cs (строки 1-75), scripts: Pack-Portable.ps1, Build-Test.ps1, Build-Release.ps1, Write-PackageManifest.ps1 (целиком), ComponentManifest.cs (grep-строки).

Не прочитано:
- **NetCat.Engine** (используются только через API): ModuleIntegrity.cs, ComponentTrust.cs, UserApprovedCoreTrust.cs, UpstreamRuntimeTrust.cs, ReviewedRuntimeTrust.cs, RuntimeTrustReceipt.cs, TorBundleTrust.cs, WinDivertDriverCleanup.cs (влияет на семантику `ZapretUpdatePreflight.Prepare` и `App.OnExit`), PrivateFiles.cs (Core), SettingsMigration.cs (Core) — миграции настроек между версиями апдейтер не трогает, проверка не выполнялась.
- **Не проверена ограниченность 90-секундного ожидания** (UPD-1a): RuntimeCoordinator.StopForShutdownAsync, Telegram.StopAsync — не читались.
- **UPD-3 файлы**: AutomaticApplicationUpdate.cs, SelectedUpdateInstaller.cs — кто ретраит отменённое обновление и кто вызывает `PortableUpdate.PrepareAsync` из UI (MainWindow.xaml.cs:716 — только строка).
- **tests\NetCat.Tests** — не читались (единственный grep-hit: RecoveryProbe\Program.cs:15); ComponentInstallJournalRecoverAll/PreparedUpdateExtraction тесты не осматривались.
- **scripts Deploy-\*/verification** (UPD-4), **artifacts/** (запрет), **PublisherCertificate.cer** (бинарный ресурс), ReleaseTool\Program.cs L1-54 (init/component-ветки).