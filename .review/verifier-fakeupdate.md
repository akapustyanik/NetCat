# Верификатор: fake-update цикл (UPD-1a..1e, CONC-3a)

## Сценарий

Живой end-to-end цикл самообновления в worktree (код приложения не чинился — только тесты):

1. **Fake release**: package-папка (NetCat.exe из `src\NetCat.UI\bin\Debug\net8.0-windows` + 9 файлов модулей
   из allowlist + README.md + `metadata/release-manifest.json` (PascalCase, netcat=1.0.6-tor.12 ==
   `ReleaseTrust.CurrentVersion`, остальные 2.0.0, реальные sha256) + `metadata/installed.json`) →
   zip file-only entries (как `scripts\Pack-Portable.ps1:104-114`) →
   `NetCat.ReleaseTool.exe <pkg> <zip>` (release-режим, `Program.cs:65-110`):
   `ValidateBuildVersion` + `PackageStagingValidator` + `PortableUpdate.VerifyAsync` + Ed25519
   (ключ `~\.netcat-release\release-key.dpapi`).
   Вывод: `Detached Ed25519 signature created. Nothing published.` — подпись сверена с встроенным
   `ReleaseTrust.PublicKey` в тесте (BouncyCastle Ed25519, `ReviewFakeUpdateTests.cs:126-133`).
   Артефакты: `review-fakeupdate\release\{NetCat-v1.0.6-tor.12-win-x64.zip, release-manifest.json, release-manifest.sig}`.
2. **Apply/crash/recovery/rename/strand/timeout/startup-recovery/exit-gate** — 13 тестов в
   `tests\NetCat.Tests\ReviewFakeUpdateTests.cs` (528 строк, 13 тестов), запуск:
   `dotnet test tests\NetCat.Tests\NetCat.Tests.csproj --filter "FullyQualifiedName~ReviewFakeUpdateTests"`
   при `DOTNET_ROLL_FORWARD=LatestMajor`, `DOTNET_CLI_TELEMETRY_OPTOUT=1` (workdir = worktree).

Итоговый прогон (дословно, `review-fakeupdate\testrun2.txt`):

```
Не пройден!: не пройдено     4, пройдено     9, пропущено     0, всего    13, длительность 1 m 44 s. - NetCat.Tests.dll (net8.0)
```

4 RED — ровно четыре заявленных дефекта; 9 GREEN-характеризаций прошли.

## Вердикты

### UPD-1a | ВОСПРОИЗВЕДЕНО (GREEN-характеризация) | P2

- **Тест**: `tests\NetCat.Tests\ReviewFakeUpdateTests.cs:330-348`
  (`SlowParentBeyondNinetySecondsCancelsUpdateWithoutRecoveryOrRestart`) — прошёл.
- **Команда**: `dotnet test --filter "FullyQualifiedName~ReviewFakeUpdateTests"` (весь класс, ~90 с на этот тест).
- **Вывод теста**: `Пройден` (в сводке `пройдено 9`).
- **Что показывает**: реальный процесс-родитель (`cmd /c ping -n 120`), internal
  `ApplyAuthenticatedJobAsync` (InternalsVisibleTo, `NetCat.Updater\AssemblyInfo.cs:3`):
  `WaitForExitAsync().WaitAsync(90s)` → `TimeoutException` не ловится внутренними catch
  (`PortableUpdate.cs:212-226` — только ArgumentException/InvalidOperationException/Win32Exception 6|87|1168) →
  `originalProcessGone=false` → ни `Recover` (:300-315), ни перезапуска (:329). Ассерт-цили:
  `InvalidOperationException("Обновление отменено. Безопасность автоматического перезапуска не подтверждена.")`
  с `InnerException=TimeoutException` (:378-387), `last-update.txt` = «Обновление отменено: TimeoutException…»
  (:317-321), журнала и `metadata/rollback` нет. Заявленный сценарий находки (.review\findings\UPD-1.md:7-19)
  воспроизведён дословно. Ограниченность самого `StopForShutdownAsync` (<90 с или нет) — **НЕ ПРОВЕРЕНО**
  (таймаут в тесте наступает до дренажа).

### UPD-1b | ВОСПРОИЗВЕДЕНО (RED) | P2

- **Тесты**: `ReviewFakeUpdateTests.cs:181-192` (`AutoApplyNeverRefreshesTheRootReleaseManifest`) — RED;
  `:197-212` (`ApplyCopiesOnlyPlanFilesLeavingExtraFilesAndOrphans`) — GREEN-характеризация.
- **Вывод (дословно)**:
  ```
  Не пройден NetCat.Tests.ReviewFakeUpdateTests.AutoApplyNeverRefreshesTheRootReleaseManifest [1 s]
  Сообщение об ошибке:
   Assert.Equal() Failure: Strings differ
               ↓ (pos 4)
  Expected: "1.0.6-tor.12"
  Actual:   "1.0.5"
               ↑ (pos 4)
  ```
- **Что показывает**: после полного Apply (10 компонентов, receipt'ы и installed.json обновлены до 2.0.0 —
  GREEN-тест :211 подтверждает) корневой `metadata/release-manifest.json` остаётся «1.0.5»: писателя у него
  в автопотоке нет (grep по src: пишет только ReleaseTool в выходную папку релиза, `Program.cs:106`;
  читает `UpdateJournal.cs:63-64` — мёртвая ветка `previous` — и `PortableUpdate.cs:37`). ExtraFiles
  (README.md) не копируются (:209), осиротевший `modules/xray/stale.dll` переживает Apply (:210).
  Все три подпункта находки (UPD-1.md:23-36) подтверждены.

### UPD-1c | ВОСПРОИЗВЕДЕНО (GREEN-характеризация + RED) | P2

- **Тесты**: `ReviewFakeUpdateTests.cs:243-262` (`RenamedFolderWithUnfinishedJournalThrowsOnEveryRead`) —
  GREEN; `:265-280` (`RenamedFolderWithUnfinishedJournalMustNotKillStartup`) — RED.
- **Вывод (дословно, RED)**:
  ```
  Не пройден NetCat.Tests.ReviewFakeUpdateTests.RenamedFolderWithUnfinishedJournalMustNotKillStartup [1 s]
  Сообщение об ошибке:
   Assert.Null() Failure: Value is not null
  Expected: null
  Actual:   System.IO.InvalidDataException: Некорректный журнал обновления.
  ```
- **Что показывает**: крах посреди Applying (SimulatedUpdateCrash) → незавершённый журнал →
  `Directory.Move(root, moved)` → `DurableUpdate.Read(moved)` бросает на UpdateJournal.cs:99
  (Root ≠ Canonical(moved)); `Recover` бросает так же (:105-107). Все входы смертельны:
  `App.xaml.cs:74`/`:82` → catch :266 «ошибка запуска» → Shutdown(1); ручное удаление журнала
  чинит запуск (:260-261 GREEN). Заявленный сценарий portable-переноса (UPD-1.md:39-47) воспроизведён.

### UPD-1d | ВОСПРОИЗВЕДЕНО (RED) | P2

- **Тесты**: `ReviewFakeUpdateTests.cs:284-302` (`UserRollbackBeforeRecoveryStrandsTheComponentJournal`) —
  RED; `:305-326` (`StrandedComponentJournalBlocksEveryLaterInstall`) — GREEN-характеризация.
- **Вывод (дословно, RED)**:
  ```
  Не пройден NetCat.Tests.ReviewFakeUpdateTests.UserRollbackBeforeRecoveryStrandsTheComponentJournal [94 ms]
  Сообщение об ошибке:
   Assert.Empty() Failure: Collection was not empty
  Collection: ["geoip: IOException: Backup компонента изменён; авт"···]
  ```
- **Что показывает**: реальный `ComponentInstallJournal.Begin` + переносы установщика
  (ModuleUpdater.cs:1151-1153) + реальный `Rollback("geoip")` (swap target↔backup, :1295-1309, журнал не
  трогает) → `RecoverAll` вечно бросает «Backup компонента изменён» (ComponentInstallJournal.cs:63),
  файл журнала не удаляется (удалители — только Commit :50 / успешный Recover :72) →
  `EnsureNoPending` блокирует последующие установки (ModuleUpdater.cs:1136, GREEN :323-324),
  старая `geoip.dat` на месте (GREEN :325). Ключ используется специально: geoip/geosite — единственные
  компоненты без trust-гейта в Rollback (ModuleUpdater.cs:1253-1280).

### UPD-1e | ВОСПРОИЗВЕДЕНО (механизм); прикладной цикл — НЕ ПРОВЕРЕНО | P2

- **Тест**: `ReviewFakeUpdateTests.cs:352-416` (`StartupRecoveryOfRunningImageRequiresExternalHelper`) —
  GREEN-характеризация (три части):
  (a) `UpdateChannel.ValidateRecoveryJob` принимает Applying-журнал с операцией NetCat.exe и возвращает
  путь backup (RecoveryChannel.cs:9-19);
  (b) `UpdateChannel.PrepareRecoveryAsync` на текущей **NotSigned** сборке бросает `InvalidDataException`
  (PublisherTrust.cs:26-29: `CreateFromSignedFile(testhost.exe)`/`IsTrusted`);
  (c) реальный `NetCat.RecoveryProbe.exe`, скопированный как `NetCat.exe` в каталог с Applying-журналом:
  вывод `{"SelfRecoveryBlocked":true,"TargetPresent":true,"Displaced":false}`, exit 0 —
  inline-`Recover` недостижим, пока процесс == `root\NetCat.exe` (UpdateJournal.cs:112-114).
- **Shell-доказательства** (вне тестов): probe `--self-recovery` — тот же JSON; копия UI-сборки
  (`review-fakeupdate\approot\NetCat.exe` + журнал Applying) — `exited=True exitcode=0 elapsed=3189ms`,
  без окна: живой NetCat (pid 60968, session 1) держит `Global\NetCat.NetworkOwner` (NetworkOwner.cs:24) →
  вторая копия уходит по ветке Show (`App.xaml.cs:56-60`), до журнала (:74-83) не доходит.
- **НЕ ПРОВЕРЕНО**: полная ветка `App.xaml.cs:76-81` (PrepareRecoveryAsync → LaunchAsync → перезапуск) —
  блокируют (1) живой NetworkOwner, (2) NotSigned-сборка (бросила бы и без elevation), (3) shell без прав
  администратора. RecoveryProbe сам это фиксирует: `SignedRecoveryIpcEndToEnd = NOT VERIFIED` (Program.cs:68).

### CONC-3a | ВОСПРОИЗВЕДЕНО (RED + GREEN-контраст) | P2

- **Тесты**: `ReviewFakeUpdateTests.cs:479-513` (`ReentrantExitDuringUpdateDrainLosesShutdownProof`) — RED;
  `:517-527` (`UpdateExitFirstKeepsShutdownProofAndAuthorizesRestart`) — GREEN-контраст.
- **Вывод (дословно, RED)**:
  ```
  Не пройден NetCat.Tests.ReviewFakeUpdateTests.ReentrantExitDuringUpdateDrainLosesShutdownProof [1 s]
  Сообщение об ошибке:
   System.IO.IOException : Подключения NetCat не удалось безопасно остановить. Обновление отменено.
  ```
- **Что показывает**: реальные STA-`MainWindow` + `MainViewModel` (паттерн Candidate32UiAuditTests.cs:32-63),
  реальный `ApplicationUpdateHandoff` с фейковыми inspect/launch (паттерн ApplicationUpdateHandoffTests.cs:114),
  реальный `ApplicationUpdateResumeStore` и реальный `StopForExitAsync`; зеркалятся только две wiring-строки
  (`MainViewModel.cs:1202` set-field, `:1204` null в finally — reflection на private-поле). Гонка:
  `ExitAsync()` #1 дренажится → цепочка обновления dequeue'ится во время дренажа → её `ExitAsync()` #2
  реентерентен (completed task, MainWindow.xaml.cs:1165) → цепочка синхронно обнуляет gate (:1204) **до**
  `Interlocked.Exchange` дренажа #1 (`MainViewModel.cs:1844`; в находке цитата :1835 — та же строка,
  сдвиг в dirty-дереве) → proof `shutdown-<token>.ok` не пишется → `RequireSuccessfulShutdown` бросает
  (PortableUpdate.cs:140-142) → хелпер откатывает и перезапускает старую версию. GREEN-контраст:
  non-race порядок (exit-first) — proof пишется, перезапуск авторизован. Детерминизм окна гонки подтверждён:
  RED падает за ~1 с, без hang.

## Варианты (variant-analysis, 5 шагов)

Паттерн-семьи по подтверждённым находкам; кандидаты — файл:строка + «почему та же ошибка».

**UPD-1a** (ограниченное ожидание родителя, чей TimeoutException уходит наверх через catch, его не ловящий):
- `src\NetCat.Updater\RecoveryChannel.cs:55` (+ catch :57 — только ArgumentException) — тот же 90-секундный
  `WaitForExitAsync().WaitAsync` на recovery-пути; TimeoutException убегает → recovery-задание умирает до
  update.lock/Recover/перезапуска (:58-67). Та же ошибка, severity та же (P2, recovery).
- `src\NetCat.Updater\PortableUpdate.cs:360-361` (catch :368 `when (failure != null)`) — 40-секундное
  ожидание smoke-перезапуска; при `failure==null` TimeoutException убегает «голым», без контекста.
  Severity ниже (только smoke-режим).
- Опорная «правильная» форма (не баг): `src\NetCat.Engine\ProcessHost.cs:181-193` — те же WaitAsync,
  но TimeoutException ловится и обрабатывается (kill + повторное ожидание).

**UPD-1b** (потребитель/ветка без писателя — мёртвый механизм):
- `src\NetCat.Updater\UpdateJournal.cs:159` — удаляет `NetCat.exe.netcat-displaced`, писателя нет нигде
  в src (единственное другое упоминание — чтение в `tests\NetCat.RecoveryProbe\Program.cs:15`, флаг всегда
  false — подтверждено выводом probe). Та же ошибка, что `previous`-ветка (:63-64): код есть, писателя нет.
  (= находка UPD-1l, P3.)

**UPD-1c** (журнал привязан к Root — на каждом потребителе бросок после переноса):
- `src\NetCat.UI\App.xaml.cs:74`, `:82` — старт (известный потребитель).
- `src\NetCat.Updater\RecoveryChannel.cs:15` (`ValidateRecoveryJob`), `:62` (`Recover`) — помощник
  умирает на том же Read.
- `src\NetCat.Updater\PortableUpdate.cs:304` — Recover внутри failure-handler → превращается в
  AggregateException (:309-313), первопричина теряется (ср. UPD-1j).
- Опорная «правильная» форма: `src\NetCat.Updater\UpdateCleanup.cs:42-46` — единственный потребитель,
  ловящий InvalidDataException от Read («Сохранён stage с некорректным журналом»).

**UPD-1d** (журнал переживает третье лицо, меняющее каталоги под ним):
- `src\NetCat.Updater\ComponentInstallJournal.cs:63-67` — три вечных branching-исхода: «Backup компонента
  изменён» (:63, известный), «Текущий компонент изменён» (:64), «Нет подтверждённого backup компонента»
  (:67) — любая внешняя мутация каталога компонента (пользователь удалил/перенёс target или backup)
  застревает так же навсегда; журнал удаляют только Commit (:50) и успешный Recover (:72). Severity ниже
  (нужно внешнее вмешательство), та же ошибка.
- `src\NetCat.Updater\ModuleUpdater.cs:1227-1345` (`Rollback`) — единственное действие с каталогами, не
  согласующееся с журналом (триггер, известный).

**UPD-1e** (self-binding запущенного образа):
- `src\NetCat.Updater\RecoveryChannel.cs:24` — «Восстановление относится к другой копии NetCat» — та же
  привязка recovery кrunning-копии (страж вместо броска).
- `src\NetCat.Updater\PortableUpdate.cs:60` — `RequireSamePublisher(ProcessPath, ProcessPath)` — та же
  семья самопроверки запущенного образа.

**CONC-3a** (gate-поле: несколько писателей, один потребитель):
- `src\NetCat.UI\MainViewModel.cs:1202/:1204/:1844` — единственный экземпляр с двумя писателями.
- Отсев (не та же ошибка): `MainViewModel.cs:468-472` (BatchScope — `Interlocked.Exchange(ref action,null)?.Invoke()`,
  но один сеттер при конструкции), `ProxyHttpClientPool.cs:21`, `ZapretService.cs:319` — single-consumer
  lease-паттерны, гонка «второй сеттер обнуляет до первого потребителя» там невозможна.

CI-правило против регрессии: для UPD-1a/1b — grep-контроль «писателя корневого release-manifest.json и
netcat-displaced» (появился писатель — пересмотреть находки); для CONC-3a — тест-пара RED+contrast из
`ReviewFakeUpdateTests.cs` (уже в наборе).

## Что живой цикл добавил сверх сьюты

1. ReleaseTool **release-режим** на fake-пакете: `release-key.dpapi` совпадает с встроенным
   `ReleaseTrust.PublicKey` (ранее было доказано только для component-режима) — Ed25519-подпись верифицируется.
2. Полный Apply с наблюдением фаз журнала (Prepared→Applying→Committed→Cleanup→удаление) и
   байт-в-байт восстановление после краха + идемпотентный Recover.
3. Реальный 90-секундный таймаут через internal `ApplyAuthenticatedJobAsync` (в сьютe не дёргался).
4. RecoveryProbe как переименованный `NetCat.exe` — `SelfRecoveryBlocked:true` (в сьютe probe не использовался).
5. Гонка CONC-3a на настоящих WPF MainWindow/MainViewModel (STA) — в сьютe exit-gate не тестировался.
6. Реальные процессы (cmd-родитель, probe-exe, копия UI-сборки в approot) — то, что сьютa фейками не даёт.

## НЕ ПРОВЕРЕНО

- Прикладная ветка запуска `App.xaml.cs:74-83` (журнал → PrepareRecoveryAsync → LaunchAsync → перезапуск):
  живой NetCat держит `Global\NetCat.NetworkOwner` (NetworkOwner.cs:24) — вторая копия выходит по ветке
  Show (App.xaml.cs:56-60, exit 0 за ~3 с без окна); плюс NotSigned-сборка и не-elevated shell.
  Полный helper-цикл (pipe «ready» ≤15 с, перезапуск) требует подписанной сборки и elevation.
- Ограниченность `StopForShutdownAsync` в реальных секундах (UPD-1a): в тесте таймаут наступает до дренажа.
- Живые `%ProgramData%\NetCat\updates` stage-leases (UpdateCleanup.SecureRoot) — в тестах stage=null
  (PortableUpdate.cs:389-390) или temp-каталоги.

## Worktree

- **Путь**: `C:\Users\akap\AppData\Local\Temp\opencode\netcat-verify` (worktree, HEAD + синхронизация с
  dirty main; `global.json` → rollForward latestMajor; SDK 10.0.400). Ничего не коммитилось.
- **Изменено**:
  - `tests\NetCat.Tests\ReviewFakeUpdateTests.cs` — новый, 528 строк, 13 тестов (4 RED / 9 GREEN).
  - `review-fakeupdate\` — артефакты цикла: `package\` (fake-пакет), `release\` (zip + подписанные
    release-manifest.json/.sig), `selfrecovery\` (probe-run), `approot\` (копия UI-сборки + журнал),
    `testrun1.txt`/`testrun2.txt` (сырые выводы прогонов).
- Код приложения в worktree не менялся.
