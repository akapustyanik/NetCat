<!-- stage3 · judge P1+UNCLEAR+NARROWED+MERGE · 2026-12-11 · completed · дословно из отчёта субагента -->

Все проверки выполнены — код прочитан по каждому пункту. Итоговый отчёт.

# JUDGE — вердикты (этап 3, 2026-12-11)

判ец: читал код сам (HEAD b435190f, working tree). Skill fp-check применён (6 gates,
«атакующий» → «реальный сценарий»). Правило merge.md соблюдено: grep по тексту цитаты,
номера строк субагентов не доверены.

## P1

- **UPD-2a: ДЕРЖИТСЯ (P1) — ДОКАЗАНО ПО КОДУ.**
  Полный путь: Build-Release.ps1:10 → Build-Test.ps1 (publish :15 без подписи;
  Write-PackageManifest :31 **без** -RequireSignature) → Pack-Portable.ps1:127-129
  (ReleaseTool = только Ed25519-подпись манифеста, Program.cs:94-108, Authenticode не
  проверяется) → Build-Release.ps1:13 «Signed assets prepared» — врёт (подписан манифест,
  не exe). Sign-Release.ps1 никем не зван (grep: только RELEASE_GUIDE.md:55 + review-доки).
  -RequireSignature существует (Write-PackageManifest.ps1:1,32 — проверка Authenticode
  Valid) но не передаётся нигде. Runtime: PortableUpdate.PrepareAsync:60
  RequireSamePublisher(ProcessPath, ProcessPath) → PublisherTrust.cs:26-27 Cryptographic
  Exception → InvalidDataException «Самообновление требует подписанную сборку» — цикл
  самообновления неподписанной установки сломан ЖЁСТКО.
  Ответ на вопрос judge: ручной документированный фикс НЕ понижает до known limitation:
  (а) Build-Release.ps1 — канонический авторелизный путь и сам рапортует «Signed»;
  (б) RELEASE_GUIDE.md:55 описывает ровно тот порядок (sign → manifest → zip), который
  пайплайн не исполняет — т.е. фикс доказывает пропущенный шаг, а не заменяет его;
  (в) сужение скептика «подписать постфактum нельзя» частично опровергнуто кодом:
  Sign-Release.ps1:8 явно предписывает «Regenerate the package manifest and ZIP hash
  after signing», но immutability (Build-Release.ps1:9, Pack-Portable.ps1:3) делает
  переделку ручным каталогом — усиливает находку. Пайплайн можно починить (встроить
  Sign-Release + -RequireSignature) — значит это баг конвейера, а не ограничение.

- **UPD-4a: ПОНЖЕ (P1 → P2) — substance ДОКАЗАНО ПО КОДУ.**
  Асимметрия реальна: Deploy-Candidate26.ps1:29 Copy-Item -Force -ToSession без
  Stop-Process; Deploy-C28:15 / C30:15 / (Run-PreFlight:17 по cite-check) имеют
  Get-Process…Stop-Process перед копией. Test-Candidate26-Startup.ps1:26 запускает
  NetCat с --autostart, finally :104-106 — только Remove-PSSession → exe жив →
  Copy-Item поверх running image = sharing violation → throw (EAP=Stop :1).
  Понижение по трём основаниям: (1) отказ ГРОМКИЙ (throw), не ложно-зелёный — framings
  «приёмка ложно-зелёная» к этому скрипту не применяется (ложно-зелёные C26-находки —
  другие: UPD-4q OpenVpnReady=$ready, UPD-4i journal); (2) скрипт исторический: grep
  по всем *.ps1 — Deploy-Candidate26 никем не зван, вытеснен Deploy-Candidate30.ps1:15
  с шагом остановки; DECISIONS v1 уже понизил до P2 («дешёвый фикс… по определению P2;
  если не вызывается из C30 — архивировать»); (3) продукт не затронут, худший сценарий —
  оператор вручную гасит процессы в госте. Итог: P2 (ограниченный сбой infrastructure).

- **ERR-11a: ПОНЖЕ (P1 → P2) — substance ДОКАЗАНО ПО КОДУ, слито в M9.**
  Цепочка подтверждена: Test-15-XraySidecarRecovery.ps1:63 $pass=…, :75 Status=
  CONFIRMED FAIL, :79 evidence пишется, exit-кода нет → exit 0;
  Run-Candidate30-Acceptance.ps1:30 & powershell.exe -File …, :34 Status="SUCCESS"
  безусловно ($LASTEXITCODE не читается; catch :38 для native exit code почти недостижим
  — ветка FAILED фактически мёртвая). grep \bexit\b|LASTEXITCODE по scripts\verification:
  ноль совпадений в acceptance\ (9 скриптов) и acceptance_c30\ (12) = 21 скрипт.
  Понижение: (1) вердикт СОХРАНЁН в двух других местах — evidence JSON (:79) и консоль
  ребёнка (агрегатор :24-26 печатает вывод) — ложно-зелёна только сводка
  acceptance-run-summary.json (читателей у неё grep'ом не найдено); (2) тот же корень и
  ТЕ ЖЕ строки (:30,34) у UPD-4b, которая в находке P2 — P1/P2-разнобой для одной
  сущности нежизнеспособен; (3) прецедент Claude по ERR-2a/b/c («ложно-красный/зелёный
  тест ≠ P1, но самая опасная среди тестовых»). Итог: P2, headline-запись темы
  «exit code напечатан/записан, но не enforced» (см. MERGE M9).

## UNCLEAR

- **SEC-3e: ОТКЛОНЕНО (FALSE) — ArgumentException недостижим, VM не нужна.**
  Дедуп OrdinalIgnoreCase ЕСТЬ, на двух уровнях: (1) PackageLimits.ExtractAsync:49
  (HashSet OrdinalIgnoreCase) + :55-56 — регистровые дубли в zip («wintun.dll» +
  «Wintun.dll») отсекаются InvalidDataException «Недопустимый состав…» (:58) ЕЩЁ ДО
  создания файлов (валидационный цикл :51-60, комментарий :50); (2) NTFS не может
  содержать две записи, отличающиеся регистром: File.Copy (ModuleUpdater.cs:587-592,
  overwrite:true) перезаписывает на месте, имя одно. Значит SafeFiles
  (ModuleIntegrity.cs:91-97, обход диска) даёт один путь на имя → ToDictionary
  (StagedExecutableTrustPolicy.cs:57-63) не видит дубль-ключ → ArgumentException
  недостижим. ComponentTrust.VerifyFiles:57-60 и Verify:32-34 — тоже OrdinalIgnoreCase,
  рассогласования регистра манифест/диск не ловят. Гап cite-check («состав реального
  zip») на вердикт не влияет: даже если zip содержит оба варианта, отказ будет
  внятным InvalidDataException :58, а не заявленным «английским ArgumentException».

- **UPD-4j: ОТКЛОНЕНО — условия находки опровергнуты кодом, VM не нужна.**
  Claim (UPD-4.md:63-67): исключение между Start-Process (:24) и inline-cleanup
  (:127-129) без finally оставляет openvpn + маршрут 7777. Опровержение по коду:
  (1) $targets валидны ДО строки 24: Get-PrivateAcceptanceTargets.ps1:10-21 проверяет
  SiteAIp/DnsServer/CorporateGateway (IPv4), SiteADomain, CorporatePrefix, иначе throw
  :23; вызов в probe:3 — до сессии :7; (2) гостевой EAP=Continue (host :5 не
  пропагируется через Invoke-Command; семья это знает — Run-NovemberVmTargeted.ps1:57
  ставит EAP внутри гостевого scriptblock, probe не ставит) → cited-векторы
  Test-Connection/Find-NetRoute (:61-67) не abort'ят гостя; (3) все .NET-пути
  защищены: :53-58 (New-NetRoute catch), :71-86, :90-106, :110-125; $nic=$null →
  null-пропагация без ошибки (:49 SilentlyContinue, :73 Parse($null) в catch);
  (4) единственный terminating-разрыв до cleanup — Start-Process :24 (openvpn.exe
  отсутствует), но тогда чистить нечего (процесс не запущен, маршрут :54 ещё не
  установлен). Остаточный гап (host EAP=Stop + Remove-PSSession прерывают гостя) —
  НЕ механизм находки и требует error record в гостевом потоке, а все источники до
  :127 caught/suppressed/без записей; Remove-PSSession executes в finally хоста :149-151
  после завершения Invoke-Command. Worst-case (гостя всё же прервали) огрублен: openvpn
  убивается на следующем прогоне (:14 — openvpn в списке), маршрут 7777 тот же
  adapter/prefix/metric → функционально эквивалентен, повторный New-NetRoute → duplicate
  → catch :56. Вердикт без VM.

## NARROWED (уровень FINAL)

- **ERR-3h: P3** — премисса опровергнута: NetCat.Tests.csproj:1 содержит
  ProjectReference ../NetCat.LifetimeProbe ReferenceOutputAssembly="false" → LifetimeProbe
  собирается при dotnet test только тест-проекта (false исключает лишь копирование
  вывода); остаётся хрупкость layout-пути bin/<cfg>/net8.0-windows
  (Candidate32FinalAuditTests.cs:23-26, Parent!.Name-эвристика). Латентно → P3.
- **UPD-2a: P1** — держится (см. P1 выше); единственная находка, уровень не меняется.
- **SEC-2c: P3** — ядро сужено верно: "" в AllowedExtensions (PackageStagingValidator.cs:84)
  + короткое замыкание :155 обнуляет проверку файлов без расширения,
  AllowedExtensionlessFiles (:74-77) мёртв; fail-open Count==0 (:162) латентен (ресурс
  встроен, csproj LogicalName); единственный потребитель ReleaseTool (Program.cs:67-68);
  расширительный контекст спасают inventory :161-167 и explicitAllowlist :169-172.
  Замечание: DECISIONS v1 «закрывает SEC-6e и SEC-7d» — оба FALSE в cite-check,
  аргумент слияния выпал; SEC-2c живёт отдельно. P3.
- **SEC-7a: P3** — сужение подтверждено кодом: OpenVpnDestinationGateway.cs:276
  Drain().WaitAsync(15s).GetResult() в Dispose; disposed ставится :267 ДО GetResult →
  faulted-задача мимо фильтров :83/:116 бросает из Dispose внутри lock(stateGate)
  (TorService.cs:594; продолжение :598-599 не исполняется; повторный Dispose bail'ит
  :267); «drain >15 с» почти недостижим (requests cancellation-aware). Ограниченный
  сбой shutdown-пути → P3.
- **SEC-4i: P3** — формальный CA5392 (9 файлов P/Invoke без
  DefaultDllImportSearchPaths); риск формален, но portable-каталог перезаписываем и
  апдейтер кладёт туда exe (PortableUpdate.cs:331-332); фикс уже слит с SEC-1f
  (DECISIONS v1: один атрибут на сборку). P3.
- **UPD-2f: P3** — хэш-пин Measurements.ps1:2 ($script:ReleaseHash) + репак ломает
  приёмку (Invoke-GuestStage.ps1:15 «Immutable release binary identity mismatch»);
  скрипты одноразовые C25-эры, артефакты отсутствуют. Латентно → P3.
- **UPD-2g: P3** — зашитые Debug-пути раннера (Test-Candidate25Evidence.ps1:7,
  Test-ZapretLifetime.ps1:15) против Release-сборки; VmAcceptance bin отсутствует вовсе;
  исторические скрипты; слито с UPD-4m (DECISIONS v1). P3.
- **UPD-2h: P3** — расхождение учёта подтверждено: global.json НА ДИСКЕ (проверено glob),
  coverage.md:4 утверждает «удалён»; SDK фактически запинен (8.0.425, latestPatch).
  Разрешить запись до сборки; уровня коду не добавляет → P3.
- **UPD-2k: P3** — гонка Test-Path→Get-Content (Test-ZapretLifetime.ps1:26-28) реальна,
  но probe пишет файл одним WriteAllText (LifetimeProbe\Program.cs:87) → false-negative
  маловероятен. P3.
- **UPD-2l: P3** — thumbprint-литерал (Remove-NetCatModules.ps1:46) ломается только при
  ротации сертификата; зависимость «без подписи UPD-2a скрипт всегда падает» —
  следствие UPD-2a, не отдельный баг; вынести thumbprint в одну точку — гигиена. P3.
- **UPD-2m: P3** — три конвенции имени артефакта (Build-Test.ps1:42 vs ModuleUpdater.cs:388
  vs Build-Release.ps1:12); текущий путь спасает -TestBuild (Build-Test.ps1:43 /
  Pack-Portable.ps1:127) → латентно. P3.

## MERGE

- **M1: НЕ КООГЕРЕНТНА как записана (merge.md:129) — чинить состав.**
  _merge.ps1:119 захардкожил «CONC-1a + CONC-2a + CONC-3a + CONC-3c + CONC-4l», но:
  CONC-1a = ProcessHost.cs:190-193, гонка readers Stop/Start (CONC-1.md:3-15; grep по
  CONC-1.md — ноль упоминаний App.xaml.cs:205/SetTelegramEnabledAsync);
  CONC-3a = реентрантный ExitAsync (CONC-3.md:9-23; цитаты MainWindow.xaml.cs:1165,
  MainViewModel.cs:1202, App.xaml.cs:142, Handoff:46, PortableUpdate:140 — не :205).
  citecheck-concnet:15/41 пометил всю группу TRUE по цитате :205 — ошибка перенесена в
  merge.md. **Корректный M1 = CONC-2a + CONC-3c + CONC-4l** (три отчёта на одной строке,
  сверено: CONC-2.md:13-15, CONC-3.md:38-43, CONC-4.md:200-202; код App.xaml.cs:205
  `() => _ = vm.SetTelegramEnabledAsync(!vm.TelegramRunning, CancellationToken.None)`
  — дословно). Финальный ID: слияние под **CONC-2a** (самый полный: unobserved +
  CancellationToken.None + обход Busy-гейта + гонка со StopForExitAsync); аспект
  CONC-3c (устаревший снимок Telegram.Running → неверный resume-тикет, CONC-3.md:41-48)
  сохранить подпунктом внутри слитой записи, не теряет. CONC-1a и CONC-3a — отдельные
  находки (CONC-3a по-прежнему сливается с CONC-3b/UPD-3c по DECISIONS v1 — другая
  группа). CONC-4b (CONC-4.md:32-38, гейт TelegramService) — sibling через :205,
  DECISIONS v1 слил в CONC-4l; оставить связанным пунктом темы «telegram не выживает
  рестарт/гонку» (+NET-6a).
- **M9: КООГЕРЕНТНА как тема «exit code напечатан/записан, но не enforced».**
  Пять локаций, один корень: UPD-4b Run-Candidate30-Acceptance.ps1:30,34 (сверено:
  SUCCESS безусловно); UPD-4c Run-Candidate25-Autostart.ps1:43,46 (дедлайн без ребута →
  BootChanged=$false, exit 0); UPD-4k Test-EnableOpenVpn.ps1:7-8 (ExitCode напечатан,
  evidence не пишется); UPD-4l Test-Vm11Connection.ps1:19-21 (Receive-Job ErrorRecord →
  Format-List, exit 0); UPD-4o Run-Candidate24-FullAcceptance.ps1:21,77,346,379
  (ExitCode зафиксирован, «completed successfully» при провале). CONC-6k FALSE
  (цитата `_ = vm.RunTestsAsync(...)` не найдена — citecheck-concnet:61) → вне M9.
  Примечание учёта: cite-FIX «UPD-4b: ModuleUpdater :950-974→:958-982» — это запись
  сдвига +8 (источник диапазона — ERR-10.md:211 read-list), НЕ цитата UPD-4b; цитата
  UPD-4b — Run-Candidate30-Acceptance.ps1:30,34. Подпункт UPD-4o(3) wipe-first
  (каталог гостя стирается до проверки исходников) — отдельная сущность, оставить
  внутри слитой записи заметкой. **К M9 присоединить:** ERR-11a (+11b/11m) и ERR-8
  exit-gate семья (8a/8c/8d/8x) + REALAPP-b — один корень propagation exit code
  (queue.md:122,124,141). Итоговый ID темы: UPD-4b.
- **Семьи (что сворачиваем в REPORT в одну тему, что раздельно):**
  Сворачиваем:
  1. «Exit code не enforced» — M9 + ERR-11a/b/m + ERR-8a/8c/8d/8x + REALAPP-b.
  2. «Текст/source-grep вместо поведения» (~25) — ERR-3a..3e, ERR-1k/1l/1m, ERR-4g..4l,
     ERR-5t/5ab, NET-6p, ERR-7b/7h, ERR-8g, ERR-11f/11o, ERR-10j/10k/10n/10o +
     presentation-строки (ERR-3n/4s/6n/9p); крыло — продакшн-классификаторы строк
     вывода бинарников (SEC-7b+SEC-1g+SEC-4g — уже merge-группа). ERR-2b FALSE — вне.
  3. «Дубли хелперов» — ERR-4n/4o, ERR-6o/6p/6w, ERR-3k, ERR-5g/5y, ERR-8l, ERR-8b-d,
     ERR-7m (канонический хелпер: root/FindRoot, FreePort, Echo-серверы, STA, wait-циклы).
  4. «Гигиена фикстур» — ERR-4p/4q, ERR-6g/6h/6i, ERR-1s/1t, ERR-3l, ERR-5r/5ac/5z/5aa/5ad,
     ERR-8b-g/j, ERR-7n/7s (temp/GUID без очистки, Dispose не в finally).
  5. «Слепые тайминги» — ERR-4t/4y, ERR-6r/6u, ERR-1r/1g, ERR-3g, ERR-5e/5h/5n/5o/5q/5w,
     ERR-8o/8p/8u/8e/8r, ERR-7e/7p/7r/7v/7cc, ERR-10i.
  6. «Silent skip» — ERR-5a/5b/5d, ERR-1i, ERR-6a, ERR-8k, ERR-7a, ERR-11g/11l, ERR-8b-b
     (тест проходит, не выполнив ничего). ERR-3h сюда НЕ включать — он в тему 8.
  7. «Локальные копии production-логики» — ERR-4a/4b/4c/4e, ERR-1a/1b/1c, ERR-9o.
  8. «bin-layout/LifetimeProbe-пути» — ERR-3h (сужена), ERR-5p/5y, ERR-1p, ERR-8b-e.
  9. «Синхронизация якорей версий/списков» — ERR-3i, ERR-7q, ERR-8v, ERR-10ac,
     ERR-11c (ДВЕ константы ReleaseHash Measurements.ps1:2 vs VerificationModel.cs:13 —
     держать видимой: спорный список verifier'а).
  10. «Политика исключений» — catch-глотание (ERR-6f/3j/5e, 8q/8s/8h, 10a/10b/10g,
     11e/11j/11k) + async-void/нет DispatcherUnhandledException (ERR-9a/9b/9r/9s/9u,
     CONC-диспетчер); крыло продакшн-фильтров: SEC-3c, SEC-4g, NET-3c/5d/CONC-5c.
  Раздельно (не сворачивать): продуктовые темы — релизный конвейер/подпись
  (UPD-2a..2e, UPD-2l/2m, SEC-6*); exit-gate завершения (CONC-3a/3b, UPD-3c);
  ProcessHost lifecycle (CONC-1a..1g, CONC-4a, SEC-2a); супервизия фоновых циклов
  (NET-2a, NET-3c); telegram (M1 + CONC-4b + NET-6a); статический трекер
  (CONC-5a, NET-2c/3d); состояние/персистенция (SEC-1a, SEC-1j/1k); ERR-10f
  (ObserverError-канал не подключён — главная находка ERR-10, queue.md:126);
  спорные verifier'а SEC-2c/ERR-3h/ERR-11c/ERR-11d — отдельными записями с финальными
  уровнями выше.

## Коллизии

- **ERR-8b → REALAPP-b: подтверждено.** Находка ERR-8b (ERR-8.md:21) — про
  RealAppAcceptance\Program.cs:271-272/308-309 (ранний return 0 до verdict-кода в
  finally; «evidence говорит fail, exit говорит pass») — имя REALAPP-b тематически
  точное (queue.md:122, merge.md:9). Пакет ERR-8b-a..o (ERR-8b.md — TestSockets и др.,
  все TRUE, merge.md:488-502) имя сохраняет. Конфликта имён после переименования нет.
- **CONC-2b → PROBE-a..e: подтверждено** (merge.md:10,164-169; queue.md:142).
  PROBE-d (CONC-2b-d) FALSE — «env читается» (citecheck) → отсеян; рабочий PROBE = a,b,c,e
  (4 находки, все P3, DECISIONS v1: 2 отложены, 2 отклонены — в REPORT как hygiene-тема).

## Итог для REPORT

- **P0: 0; P1: 1 [UPD-2a]** — релизный конвейер не зовёт Sign-Release.ps1:
  Build-Release.ps1:13 рапортует «Signed assets prepared» при неподписанном exe,
  -RequireSignature (Write-PackageManifest.ps1:32) не передаётся, runtime
  RequireSamePublisher (PortableUpdate.cs:60 → PublisherTrust.cs:26-27) жёстко блокирует
  самообновление. Ручной фикс (RELEASE_GUIDE.md:55) не понижает: пайплайн не исполняет
  собственный документированный порядок.
- **Понижено до P2: UPD-4a** (громкий отказ, исторический скрипт, продукт цел),
  **ERR-11a** (вердикт сохранён в evidence/консоли; тот же корень и строки, что
  UPD-4b — слить в тему M9).
- **UNCLEAR закрыты без VM:** SEC-3e — FALSE (ArgumentException недостижим:
  PackageLimits.cs:49,56 дедуп + NTFS); UPD-4j — ОТКЛОНЕНО (targets валидны до :24,
  guards, гостевой EAP=Continue; worst-case самоилесящийся).
- **Итог по уровням judge:** P1×1, P2×2 (UPD-4a, ERR-11a→M9), NARROWED×11 — все P3
  кроме UPD-2a (P1); M1 исправлена (CONC-2a+CONC-3c+CONC-4l; CONC-1a/CONC-3a выведены);
  M9 когерентна (+ERR-11a/11b/11m, ERR-8 exit-gate семья, REALAPP-b); коллизии
  подтверждены.
- **Топ-тем REPORT:** (1) релизный конвейер и подпись (UPD-2a P1 + UPD-2c..2e, UPD-2l/2m,
  SEC-6*, воспроизводимость); (2) exit code propagation (M9+ERR-11a+ERR-8+REALAPP-b —
  самая большая кросс-пакетная тема, ~15 находок один корень); (3) «текст вместо
  поведения» (~25 + классификаторы); (4) продуктовые: ProcessHost lifecycle, exit-gate
  завершения, telegram-гонки, супервизия циклов, статический трекер, состояние;
  (5) гигиена тест-инфраструктуры (хелперы/фикстуры/тайминги/silent skip — темы 3-8).
- Для verifier (этап 4): воспроизведения P1×1 (UPD-2a — без VM: grep вызовов + чтение
  цепочки достаточно; опционально подпись fake-exe), спорные SEC-2c/ERR-3h/ERR-11c/
  ERR-11d + variant-analysis weak exit-gate и Status-as-truth (queue.md:74).

---

Два замечания сверх формата, важных для оркестратора:

1. **M1 в merge.md содержит ошибку состава** (CONC-1a и CONC-3a не относятся к App.xaml.cs:205) — это единственное место, где cite-check «TRUE» не выдержал сверки с файлами находок. _merge.ps1:119 нужно править, иначе REPORT унаследует неверную группу.
2. **cite-FIX строка «UPD-4b: ModuleUpdater :950-974→:958-982»** (merge.md:106) — учётная запись сдвига +8, а не цитата UPD-4b; у UPD-4b цитата одна (Run-Candidate30-Acceptance.ps1:30,34). В REPORT не путать.