<!-- пакет UPD-2 · rev-updates · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт UPD-2 — rev-updates (слепой прогон)

**Пакет**: ReleaseTool + скрипты сборки/релиза + конфиги сборки (18 по coverage + 5 верхнеуровневых приёмочных из задания + bin/modules.lock.json + глобальные конфиги). Прочитано: `src\NetCat.ReleaseTool\Program.cs` (1-110), 16 скриптов пакета, 5 acceptance-скриптов, `NetCat.sln`, `Directory.Build.props`, 6 src-csproj + `NetCat.Tests`/`LifetimeProbe`/`VmAcceptance` csproj, `bin\modules.lock.json`, `global.json`, плюс опорные файлы контракта: `PackageComponentAllowlist.json`, `TrustedTor.json`, `TrustedModules.json`, `ReleasePublicKey.hex`, `app.manifest`, `TelegramHttp2Wheels.json`, `Import-VerifiedTorBundle.py`, `Add-TelegramHttp2Runtime.py`, `PortableUpdate.cs`, `ReleaseTrust.cs`, `ComponentManifest.cs`, `PackageStagingValidator.cs`, `SignedComponentUpdates.cs`, `UpdateJournal.cs`, `TorUpdates.cs`, `PublisherTrust.cs`, `ModuleUpdater.cs` (фрагменты 100-229, 225-304, 330-459, 1195-1254), `ModuleIntegrity.cs` (80-103), листинги `bin/`, `artifacts/`, `src/`.

---

## 1. Карта контракта ReleaseTool ↔ Updater ↔ потребитель артефактов

**Цепочка (кто что читает):**

1. **Fetch-скрипты → `bin/`**: `Fetch-OfficialModules.ps1:36-70` (sing-box/xray/zapret/tg-ws-proxy/wintun/openvpn, lock-записи с digest-проверкой), `Fetch-Geodata.ps1:16-34` (geoip/geosite + `netcat-source.json` + SOURCE.txt, floating `releases/latest`), `Fetch-TelegramHeadless.ps1:26-59` (embedded Python 3.13.15 → `NetCat.Telegram.exe`, wheels, `runtime.lock.json`), `Fetch-OfficialTor.ps1:20-45` + `Import-VerifiedTorBundle.py:76-93` (GPG-VALIDSIG, `bin/tor`, `netcat-source.json`, запись tor в lock — `Import-VerifiedTorBundle.py:85-91`).
2. **Build-Test → staging → `artifacts/NetCat-$BuildName`**: publish UI single-file (`Build-Test.ps1:15`), `bin/*` → `modules/` (`:18`), `PublisherCertificate.cer` → `NetCat-Publisher.cer` (`:21`), `Write-PackageManifest.ps1` → `metadata/release-manifest.json` + `metadata/installed.json` (`:60-63`), `Assert-ImmutableRelease.ps1` (инвентарь+SHA-256 против прошлых релизов той же версии, `:26-30`), move/удаление temp (`Build-Test.ps1:33-38`).
3. **Pack-Portable → ZIP + подпись ReleaseTool**: манифест-дрейвый allowlist и хэши (`Pack-Portable.ps1:44-57`), reparse/forbidden/PEM-хэш (`:62-88`), ZIP (`:104-114`), `zip.sha256` (`:125`), `dotnet run ReleaseTool -- $taskRoot $taskArchive` (`:128`).
4. **ReleaseTool sign-ветка** (`Program.cs:65-110`): `PortableUpdate.VerifyAsync(folder)` читает `metadata/release-manifest.json` (`PortableUpdate.cs:15,35-52`), `ReleaseTrust.ValidateBuildVersion` сверяет manifest.Version ↔ CurrentVersion (Updater-сборка) ↔ ProductVersion exe (`Program.cs:70`, `ReleaseTrust.cs:14-20`), имя zip `NetCat-v{V}-win-x64.zip` (`Program.cs:71`), extras → `AllowedRootFiles` (`Program.cs:72-82`), zip-entries → `BuildTrustedAllowlist` (`:83-92`), подписанный манифест (Channel/Package/ExtraFiles) + `.sig` через `FileMode.CreateNew` в каталог архива (`:94-107`).
5. **ReleaseTool component-ветка** (`Program.cs:32-64`): чистый каталог компонента → `{key}-{version}-win-x64.zip` + `netcat-component.json` + `netcat-component.sig`; ключ сверяется с embedded `ComponentTrust.PublicKey` (`:45`).
6. **Потребители**: приложение скачивает с GitHub `release-manifest.json`+`.sig` из каталога asset'а (`ReleaseTrust.cs:54-62`), проверяет канал/версию/имя asset/`IsNewer` (`ReleaseTrust.cs:29-46`), распаковывает zip по SHA-256 и сверяет внутренний манифест + все ExtraFiles (`PortableUpdate.cs:79-83`, `ReleaseTrust.cs:63-79`). Компоненты: discovery upstream → `modules-{key}-{version}/` → `netcat-component.json/.sig` (`SignedComponentUpdates.cs:12-16,27-42`). Runtime-версии: `installed.json` / `netcat-source.json` / `modules/modules.lock.json` / component-receipt (`ModuleUpdater.cs:255-271`); `installed.json` синхронизируется после установки модуля (`ModuleUpdater.cs:1213-1225`) и транзакцией обновления (`UpdateJournal.cs:80`).

**Согласованность версий/подписей/составов обеспечена в точках**: props↔manifest↔exe (ValidateBuildVersion), Ed25519-ключ↔embedded hex (Program.cs:45,102), состав пакета↔allowlist (Write-PackageManifest:28, Pack-Portable:78-79), immutability релиза (Assert-ImmutableRelease:29, ReleaseTrust.RememberVersion:88-99). Дыры — ниже.

---

## 2. Находки

**UPD-2a | P1 | scripts\Build-Test.ps1:15; scripts\Build-Release.ps1:13; scripts\Sign-Release.ps1:8; src\NetCat.Updater\PublisherTrust.cs:26-29; src\NetCat.Updater\PortableUpdate.cs:60**

> `dotnet publish src/NetCat.UI/NetCat.UI.csproj -c Release -r win-x64 --self-contained true -o $taskOutput -p:CandidateName=$candidateName -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -warnaserror` (Build-Test.ps1:15)
> `Write-Output "Signed assets prepared in $taskAssets. NOT PUBLISHED."` (Build-Release.ps1:13)
> `Write-Output 'Signature verified. Regenerate the package manifest and ZIP hash after signing.'` (Sign-Release.ps1:8)
> `try { using var certificate=X509Certificate.CreateFromSignedFile(current); }` / `catch(System.Security.Cryptography.CryptographicException) { throw new InvalidDataException("Самообновление NetCat требует подписанную сборку. Для неподписанного тестового EXE используйте новую тестовую папку."); }` (PublisherTrust.cs:26-27)

- **Условия.** Релиз готовится автоматическим путём Build-Release.ps1/Build-Test.ps1. Ни один скрипт и ни один workflow не вызывает Sign-Release.ps1 (grep по scripts и .github:唯一 вхождение — RELEASE_GUIDE.md:55, ручной порядок); `Write-PackageManifest -RequireSignature` тоже никем не передаётся (grep: только определение, Write-PackageManifest.ps1:1,32). Publish не подписывает (в UI-csproj нет ключа/SignTool).
- **Что сломается.** Упало на шаге «publish→manifest→zip» ⇒ в `artifacts/release-$V` NetCat.exe без Authenticode, хотя скрипт рапортует «Signed assets prepared» (подписан только Ed25519-манифест). На жизни: любое самообновление упирается в `RequireSamePublisher` (PortableUpdate.cs:60) — неподписанный установленный exe ⇒ «Самообновление NetCat требует подписанную сборку», неподписанный payload ⇒ «Обновление подписанной программы должно иметь доверенную подпись» (PublisherTrust.cs:29). Подписать постфактум нельзя, не сломав конвейер: подпись меняет хэш exe ⇒ манифест устаревает (Pack-Portable.ps1:56 «Manifest mismatch»), а zip уже существует (Pack-Portable.ps1:3 «Archive already exists»). Модульные обновления (без PublisherTrust) при этом продолжают работать — ломается именно цикл обновления приложения.
- **Как опровергнуть.** Оператор каждый релиз вручную проходит порядок RELEASE_GUIDE.md:55 (подпись → пересоздание манифеста → pack) и Build-Release.ps1 в этом случае просто не используется/используется только для черновиков; либо UI-обёртка (SelectedUpdateInstaller, UPD-3) деградирует молча, и «слом» не виден пользователю.

**UPD-2b | P2 | src\NetCat.ReleaseTool\Program.cs:12,26 (ср. 15-16,19)**

> `var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));` (Program.cs:12)
> `File.WriteAllText(Path.Combine(repo, "src/NetCat.Updater/ReleasePublicKey.hex"), Convert.ToHexString(key.GeneratePublicKey().GetEncoded()) + "\n");` (Program.cs:26)

- **Условия.** Запуск `ReleaseTool init` из стандартной глубины сборки (`src\NetCat.ReleaseTool\bin\Release\net8.0-windows\` — единственный вызываемый из скриптов сценарий — `dotnet run --project src/NetCat.ReleaseTool`, Pack-Portable.ps1:128). Четыре `..` из BaseDirectory дают `D:\MyNetCat_v1.0\src`, а не корень репозитория (корень — пять).
- **Что сломается.** Упало на шаге «init ⇒ запись публичного ключа» ⇒ путь `D:\MyNetCat_v1.0\src\src\NetCat.Updater\ReleasePublicKey.hex`, каталога `src\src` нет (листинг `src/`: 6 проектов, без вложенного src) ⇒ `DirectoryNotFoundException` уже после записи приватного ключа (`:25`); повторный init блокируется `:19` «Release key already exists; never silently rotate it.» — init становится односторонним: ключ есть, hex не рассылается ни в Engine (`NetCat.ComponentPublicKey`), ни в Updater (`NetCat.ReleasePublicKey`) — оба эмбедят один файл (NetCat.Engine.csproj:1, NetCat.Updater.csproj:3). Попутно: guard `:15` («must be outside the repository») проверяет только подкаталог `src\` — ключ в корне репозитория проходит.
- **Как опровергнуть.** Инициализация ключа исторически выполнена из другой глубины/руками (hex в репозитории есть и нетронут), `init` больше не вызывается; либо ReleaseTool когда-либо публикуется в раскладку с иной глубиной BinDir.

**UPD-2c | P2 | scripts\Build-Test.ps1:6-8; scripts\Write-PackageManifest.ps1:38; src\NetCat.Updater\PortableUpdate.cs:38,42; scripts\Pack-Portable.ps1:129**

> `if (-not (Test-Path -LiteralPath 'bin/modules.lock.json')) { throw 'Run scripts/Fetch-OfficialModules.ps1 first' }` … (Build-Test.ps1:6-8 — три pre-check, tor среди них нет)
> `if($taskKey -eq 'tor' -and -not (Test-Path -LiteralPath (Join-Path $taskRoot 'modules/tor'))) { continue }` (Write-PackageManifest.ps1:38)
> `if(manifest.Schema!=1 || manifest.Components.Count!=Keys.Count || !manifest.Components.Select(c=>c.Key).ToHashSet().SetEquals(Keys)) throw new InvalidDataException("Неполный пакет NetCat или неизвестный формат.");` (PortableUpdate.cs:38)

- **Условия.** `bin/tor` отсутствует (Fetch-OfficialTor не выполнялся: требует GnuPG из `C:\Program Files\Git` и python — Fetch-OfficialTor.ps1:20-21,44; Build-Test его результат не проверяет).
- **Что сломается.** Падение на шаге «Pack-Portable → ReleaseTool sign» ⇒ zip и zip.sha256 уже созданы (Pack-Portable.ps1:107-125), а `VerifyAsync` требует ровно 10 компонентов (`Keys.Count`, PortableUpdate.cs:16,38) ⇒ «Неполный пакет NetCat или неизвестный формат» ⇒ `:129` «Detached release signing failed. Do not publish the archive.»; повтор Pack-Portable упирается в `:3` «Archive already exists» — полуфабрикат остаётся на диске, требуется ручная зачистка. Writer и reader расходуются: Write-PackageManifest терпимо пропускает tor, потребитель — нет. Вариант той же рассинхронизации: `modules/tor` есть, но нет ни `netcat-source.json`, ни tor-записи в lock ⇒ `Version=null` ⇒ NRE в `ParseVersion` (ModuleUpdater.cs:237 `value.TrimStart`) вместо внятной ошибки.
- **Как опровергнуть.** Fetch-OfficialTor гарантированно выполняется до Build-Test кем-то ещё (документированный порядок вне скриптов), либо `dotnet test` падает раньше на фикстуре tor — тогда «Неполный пакет» недостижим.

**UPD-2d | P2 | scripts\Fetch-TelegramHeadless.ps1:38; src\NetCat.Engine\PackageComponentAllowlist.json:102-115,140-145,408-420; scripts\Pack-Portable.ps1:82-86; scripts\Write-PackageManifest.ps1:28**

> `python -m pip download --index-url https://pypi.org/simple --only-binary=:all: --platform win_amd64 --python-version 313 --dest $taskWheels 'cryptography==46.0.5' certifi` (Fetch-TelegramHeadless.ps1:38)
> `"modules/tg-runtime/Lib/site-packages/certifi-2026.7.22.dist-info/METADATA",` (PackageComponentAllowlist.json:112 — и аналогично cffi-2.1.1:142, pycparser-3.0:416)
> `if($pemHash -ne $trustedCacertHash) { throw "PEM certificate hash mismatch: $norm" }` (Pack-Portable.ps1:85)

- **Условия.** Повторный прогон Fetch-TelegramHeadless после нового релиза certifi (или transitively cffi/pycparser) на PyPI. `certifi` не запинен (в отличие от `cryptography==46.0.5` и от `TelegramHttp2Wheels.json` с точными url+sha256 для anyio/h11/h2/hpack/httpcore/httpx/hyperframe/idna/typing_extensions); pip резолвит систему-`python`, а не embedded 3.13.15. Текущее состояние на диске согласовано (листинг `bin/tg-runtime/Lib/site-packages`: certifi-2026.7.22, cffi-2.1.1, pycparser-3.0 — все в allowlist).
- **Что сломается.** Падение на шаге «Write-PackageManifest/Pack-Portable» ⇒ новый `certifi-2026.X.dist-info` отсутствует в allowlist ⇒ «Unapproved component file in staging: …» (Write-PackageManifest.ps1:28 / Pack-Portable.ps1:79) или, если dist-info совпал бы, а cacert.pem изменился ⇒ «PEM certificate hash mismatch» (:85; константа `9CC2A774…` — PackageStagingValidator.cs:9). Сообщение далёко от причины (плавающий pip-резолв), чинится правкой allowlist/пина вручную.
- **Как опровергнуть.** Кэш pip/отсутствие новых версий PyPI держит состав неизмennым годами; либо allowlist систематически обновляется в том же коммите, что и колесо; либо резолв фактически детерминирован индексом.

**UPD-2e | P2 | scripts\Build-Release.ps1:7-10; scripts\Build-Test.ps1:12; листинг artifacts\**

> `$taskFolder=Join-Path $taskRoot "artifacts/NetCat-$Version"` / `$taskAssets=Join-Path $taskRoot "artifacts/release-$Version"` / `if((Test-Path -LiteralPath $taskFolder) -or (Test-Path -LiteralPath $taskAssets)) { throw 'Existing release assets are immutable; never overwrite them.' }` (Build-Release.ps1:7-9)
> `$taskDestination = Join-Path $taskRoot "artifacts/$BuildName"` (Build-Test.ps1:12; Build-Release зовёт Build-Test с тем же именем: `-BuildName "NetCat-$Version"`, Build-Release.ps1:10)

- **Условия.** Версия V сначала собрана как тест (Build-Test создаёт `artifacts/NetCat-V`), затем запускается Build-Release для той же V. Текущее дерево это подтверждает: в `artifacts/` есть `NetCat-1.0.6-tor.10\` и `NetCat-1.0.6-tor.11\`, но нет `release-1.0.6-tor.10\`/`release-1.0.6-tor.11\` (при том что для tor.8/tor.9 есть обе пары).
- **Что сломается.** Падение на входе Build-Release ⇒ «Existing release assets are immutable; never overwrite them.», хотя каталог — тестовая сборка, а не релизные ассеты; единственный путь дальше — вручную удалить/переименовать `NetCat-V`. Альтернативная согласующаяся трактовка текущего состояния: Build-Release для tor.10/11 уже падал здесь же либо на проверке ключа Pack-Portable.ps1:14 — в обоих случаях релизные ассеты для текущей версии не подготовлены.
- **Как опровергнуть.** На практике релизassets всегда готовятся до тестовой сборки той же версии (порядок обратный), либо удаление `NetCat-V` перед Build-Release — документированная норма (RELEASE_GUIDE не читан целиком — см. «Не прочитано»).

**UPD-2f | P3 | scripts\Pack-Candidate25-Release.ps1:7-8,13,17-27; scripts\Build-Test.ps1:15,21; scripts\verification\Measurements.ps1:2; scripts\verification\Invoke-GuestStage.ps1:15**

> `if (Test-Path -LiteralPath $taskDestination) { Remove-Item -LiteralPath $taskDestination -Recurse -Force }` (Pack-Candidate25-Release.ps1:7-8)
> `$script:ReleaseHash = 'C14B5FAC884BB570489E06E2BA694AD9BEEFFA1ECFF281BB9A5D8F7DCBF68BAE'` (Measurements.ps1:2)
> `if ((Get-FileHash -LiteralPath $exe).Hash -ne $script:ReleaseHash) { throw 'Immutable release binary identity mismatch.' }` (Invoke-GuestStage.ps1:15)

- **Условия.** Перепак Candidate25 под тем же BuildName; либо сравнение candidate-пакета с release-пакетом.
- **Что сломается.** (1) Acceptance-комплект прибит к одному историческому хэшу exe: перепак ⇒ новый бинарник ⇒ все гостевые стадии валятся на «Immutable release binary identity mismatch», хотя кандидат валиден. (2) Расхождение составов: Pack-Candidate25-Release не копирует `NetCat-Publisher.cer` (в Build-Test.ps1:21 копируется), не даёт `-warnaserror` (ср. Build-Test.ps1:15) и не делает pre-check fetch-результатов (ср. :6-8) — candidate-пакет структурно беднее release-пакета; при этом Build-Test валидирует кандидата другим набором проверок, чем Pack-Candidate25-Release.
- **Как опровергнуть.** Candidate-скрипты одноразовые (артефакты Candidate24/25 уже отсутсвуют в `artifacts/`), перезапуск не планируется; расхождение cer'а ни один потребитель не читает (runtime берёт сертификат из embedded-ресурса `NetCat.PublisherCertificate`, NetCat.Updater.csproj:3).

**UPD-2g | P3 | scripts\Test-Candidate25Evidence.ps1:7; scripts\Test-ZapretLifetime.ps1:15; scripts\Run-Candidate25-FullSystemAcceptance.ps1:101-104; scripts\Run-Candidate24-FullAcceptance.ps1:27,31**

> `$Runner = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\tests\NetCat.VmAcceptance\bin\Debug\net8.0-windows\NetCat.VmAcceptance.exe'))` (Test-Candidate25Evidence.ps1:7)
> `$taskProbe=Join-Path $taskRoot 'tests/NetCat.LifetimeProbe/bin/Debug/net8.0-windows/NetCat.LifetimeProbe.exe'` (Test-ZapretLifetime.ps1:15)
> `throw "Input zip not found at $inputZipLocal. Build and package it first."` (Run-Candidate25-FullSystemAcceptance.ps1:103)

- **Условия.** Повторный запуск приёмочных скриптов «как есть». VmAcceptance не входит в sln (NetCat.sln:8-23 — только Core/Engine/Network/Updater/UI/Tests/LifetimeProbe), LifetimeProbe собирается в Release (coverage.md:113-114), а пути зашиты на `bin\Debug`; входные zip/папки Candidate24/25 в текущем `artifacts/` отсутствуют (листинг: ни `Candidate24-vm-input.zip`, ни `NetCat-1.0.0-beta.1-Candidate24/25`, ни `Gemini-Candidate25-full-audit`).
- **Что сломается.** Шаг «acceptance» ⇒ Immediate failure: FullSystemAcceptance — явный throw (:103), FullAcceptance — ошибка Copy-Item на несуществующем `$inputZipLocal` (:27-28), Evidence/ZapretLifetime — пропуск/throw на отсутствии exe. Скрипты переживаемы только вместе со своими артефактами.
- **Как опровергнуть.** Скрипты — историческая память одного аудита (артефакты собраны и удалены), повторный запуск не в контракте.

**UPD-2h | P3 | global.json:1-7; .review\coverage.md:4; scripts\Pack-Candidate25-SourceSnapshot.ps1:26**

> `"version": "8.0.425", "rollForward": "latestPatch", "allowPrerelease": false` (global.json:3-5)

- **Условия.** Расхождение источников: coverage.md:4 и задание утверждают «global.json удалён из дерева (git status: D)», но на диске файл существует и читается (sdk 8.0.425, rollForward latestPatch, allowPrerelease false). SourceSnapshot включает `global.json` в regex корневых файлов (:26) — т.е. снапшот ожидает его наличие.
- **Что сломается.** Если версия «удалён» верна (файл восстановлен после снапшота coverage — неизвестно): SDK не запинен ⇒ машины/CI с другим SDK 8.x собирают по-разному (Deterministic=true сглаживает, но `-warnaserror`-порог чувствителен); при наличии на диске — наоборот, всё запинено и замечание coverage устарело. Само по себе — расхождение учёта, не кода.
- **Как опровергнуть.** `git status` на текущий момент покажет наличие/отсутствие файла; либо повторный запуск Build-Test на машине с SDK ≠ 8.0.4xx пройдёт/упадёт одинаково.

**UPD-2i | P3 | src\NetCat.Updater\SignedComponentUpdates.cs:15,40-41; src\NetCat.Updater\ModuleUpdater.cs:103-104; src\NetCat.ReleaseTool\Program.cs:35,37**

> `return $"https://github.com/akapustyanik/NetCat/releases/download/modules-{key}-{version}/";` (SignedComponentUpdates.cs:15)
> `catch(HttpRequestException e)when(e.StatusCode==System.Net.HttpStatusCode.NotFound) {Log?.Invoke($"UPDATE_CHECK module={upstream.Key} result=blocked reason=publisher-manifest-unavailable");return upstream;}` (SignedComponentUpdates.cs:40-41)
> `return "Обновление найдено, но ещё не одобрено издателем NetCat";` (ModuleUpdater.cs:104)

- **Условия.** `ReleaseTool component <key> <version>` вызван с форматом версии, не совпадающим с upstream-тегом (sing-box/xray/tg-ws-proxy в lock — с «v»: `v1.14.3`, `v26.3.27`, `v1.11.1`; zapret/tor — без). Tool принимает оба (`^v?\d+…`, SignedComponentUpdates.cs:14; docs\CANDIDATE29_HANDOFF.md:40 показывает `vX.Y.Z`), но tag GitHub-релиза компонента обязан совпасть с `modules-{key}-{upstreamTag}` посимвольно.
- **Что сломается.** Расхождение «v» ⇒ 404 при discovery ⇒ тихий блок: пользователь видит «Обновление найдено, но ещё не одобрено издателем NetCat», хотя подписанный пакет существует — под другим тегом; причина только в Log.
- **Как опровергнуть.** Оператор всегда копирует версию из lock/upstream-тега дословно; либо 404 когда-либо детектируется acceptance-скриптами (Run-Candidate25-FullSystemAcceptance стадия Updater).

**UPD-2j | P3 | NetCat.sln:8-23; scripts\Build-Test.ps1:10; scripts\Pack-Portable.ps1:128**

> `dotnet test NetCat.sln -c Release -warnaserror @taskTestFilter --logger "trx;LogFileName=$BuildName.trx" --results-directory "artifacts/$BuildName-test-results"` (Build-Test.ps1:10)
> `dotnet run --project (Join-Path (Split-Path $PSScriptRoot -Parent) 'src/NetCat.ReleaseTool') -c Release -- $taskRoot $taskArchive` (Pack-Portable.ps1:128)

- **Условия.** Любая правка ReleaseTool/Updater-кода, который он исполняет.
- **Что сломается.** ReleaseTool (и 6 probe-проектов) вне sln (NetCat.sln:8-23) ⇒ `-warnaserror` и тестовый прогон его не касаются; единственный гейт — упавший `dotnet run` на шаге pack (Pack-Portable.ps1:129). Ошибки видны, предупреждения — никогда; регрессий в Updater, которые ловят тесты sln, для ReleaseTool нет.
- **Как опровергнуть.** Отдельный CI-вызов `dotnet build src/NetCat.ReleaseTool -warnaserror` существует вне .github (grep по .github — пусто).

**UPD-2k | P3 | scripts\Test-ZapretLifetime.ps1:26-28**

> `Wait-Check { (Test-Path -LiteralPath $taskFile) -or $taskOwner.HasExited }` / `if($taskOwner.HasExited) {throw $taskError.Result}` / `$taskChildId=[int]((Get-Content -Raw -LiteralPath $taskFile | ConvertFrom-Json)[0])` (Test-ZapretLifetime.ps1:26-28)

- **Условия.** Owner-процесс читает файл команды в момент частичной записи JSON.
- **Что сломается.** Гонка «файл есть ≠ файл дочитан» ⇒ ConvertFrom-Json на обрезанном содержимом ⇒ false-negative: отчёт `Success=false` + exit 1 при живом цикле. Смягчается тем, что файл мал и, вероятно, пишется одним WriteAllText.
- **Как опровергнуть.** Probe пишет файл атомарно (единая запись < 4 КБ) либо повторный прогон стабильно проходит шесть циклов.

**UPD-2l | P3 | scripts\Remove-NetCatModules.ps1:44-46**

> `if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne '167454D556EADE28134733A1BB2599F2D4BF8978') {throw 'The cleanup executable must have a valid trusted NetCat Publisher signature.'}` (Remove-NetCatModules.ps1:46)

- **Условия.** Смена/продление сертификата издателя (отпечаток зашит литералом).
- **Что сломается.** Путь удаления модулей закрытой установки ⇒ «cleanup executable must have a valid trusted NetCat Publisher signature» доvsно до похода за WinDivert; связка с PublisherCertificate.cer не проверяется скриптом ( cer бинарен — сверка недоступна без shell).
- **Как опровергнуть.** Отпечаток совпадает с встроенным `NetCat.PublisherCertificate` (NetCat.Updater.csproj:3) и ротация certificates предусмотрена только через перевыпуск того же ключа.

**UPD-2m | P3 | scripts\Build-Test.ps1:42; src\NetCat.Updater\ModuleUpdater.cs:388**

> `$taskArchiveName=if($candidateName -ne 'Release'){"$BuildName.zip"}else{"NetCat-v$taskVersion.zip"}` (Build-Test.ps1:42)
> `var tag=root["tag_name"]!.ToString(); var name=$"NetCat-{tag}-win-x64.zip";` (ModuleUpdater.cs:388)

- **Условия.** Кто-то публикует zip, собранный путём `Build-Test.ps1 -Archive` для не-candidate BuildName, как GitHub asset.
- **Что сломается.** Имя `NetCat-v{V}.zip` без `-win-x64` не совпадает ни с ожиданием discovery (`NetCat-{tag}-win-x64.zip`), ни с проверкой ReleaseTool (`NetCat-v{V}-win-x64.zip`, Program.cs:71), ни с Build-Release (`NetCat-v$Version-win-x64.zip`, Build-Release.ps1:12) — три конвенции одного артефакта; путь спасает только то, что Build-Test всегда упаковывает с `-TestBuild` (:43), пропуская ReleaseTool.
- **Как опровергнуть.** `-Archive` вне candidate-имён nikem не используется; публикация всегда из `artifacts/release-$V`.

---

## 3. Заметки (не находки)

- **Тестовый фильтр релиза**: Build-Test.ps1:9-10 по умолчанию исключает `Category!=ExternalTorAcceptance&Category!=LocalSignedTorAcceptance`; Build-Release не передаёт `-IncludePrivateAcceptance` — т.е. релизный прогон тестов подписанный-Tor-приёмку не покрывает.
- **Lock на диске** (bin\modules.lock.json): порядок записей [xray, zapret, wintun, openvpn, sing-box, tg-ws-proxy, geoip, geosite, tor] не совпадает с порядком, который производят скрипты ([sing-box, xray, zapret, tg-ws-proxy, wintun, openvpn] + geoip/geosite в конце Fetch-Geodata + tor в конце Import-VerifiedTorBundle.py:88-90) — lock правился вручную; потребители ищут по `key`, функционально безопасно, но воспроизводимость «pipeline ⇒ lock» нарушена.
- **Fetch-Geodata floating**: `releases/latest` (:4) ⇒ перепрогон меняет версии geoip/geosite ⇒ тот же Version с другим содержимым ловится Assert-ImmutableRelease.ps1:29 — by design, но это «мина замедленного действия» при пересборке без смены версии props.
- **Согласованность текущего дерева**: `bin/tg-runtime` и `bin/tg-ws-proxy` и `bin/tor` точно покрываются PackageComponentAllowlist.json; `bin/tor` содержит `netcat-component.json/.sig/tor-official.json/netcat-source.json` — т.е. tor-компонент когда-то подписывался и вливалcsя в bin; `modules/tor` пакета получит те же файлы (owned: PortableUpdate.cs:33).
- **Состояние artifacts**: `NetCat-1.0.6-tor.11` существует с `metadata/`, `modules/`, `NetCat-Publisher.cer`, `NetCat.exe`, README, THIRD_PARTY_NOTICES (т.е. собран через Build-Test), но `release-1.0.6-tor.11` нет — релизные ассеты для текущей версии не подготовлены (см. UPD-2e); Authenticode-статус NetCat.exe проверить без shell нельзя.
- **app.manifest**: `requireAdministrator` (NetCat.UI\app.manifest:1) — весь запуск elevated; ReleaseTool — asInvoker (csproj без манифеста), ключ DPAPI CurrentUser (Program.cs:25,97) — тот же пользователь, что и packaging-процесс; elevation-разрыва в конвейере не видно.

---

## 4. Не прочитано

- **Моя тема — прочитано полностью**: Program.cs (ReleaseTool), все 16 скриптов пакета, 5 acceptance-скриптов задания, sln, Directory.Build.props, csproj src×6 + tests×2 (+VmAcceptance), modules.lock.json, global.json, Directory.Build.targets (не существует).
- **Из опорных файлов контракта — фрагментами**: `ModuleUpdater.cs` (~1346 строк; прочитано 100-229, 225-304, 330-459, 1195-1254 — не прочитаны 1-99, 305-329, 460-1194, 1255+); `ModuleIntegrity.cs` (только 80-103; тело CheckPath/Acquire не читалось); `ComponentInstallJournal.cs`, `UpdateCleanup.cs`, `PublisherCertificateTrust.cs`, `StagedExecutableTrustPolicy.cs`, `RecoveryChannel.cs` — не читались (пакет UPD-1/SEC-3).
- **`.review/findings/*.md`** — 17 отчётов (включая SEC-6 и UPD-1 по моей же теме) — не читались, только всплывшие grep-строки; conclusions приняты вслепую.
- **`Measurements.ps1`, `Invoke-GuestStage.ps1`** — только grep-строки (2 и 15); полные тела не читались (пакет UPD-4/ERR-11).
- **docs/** — только grep-хиты (CANDIDATE29_HANDOFF.md:40, NETCAT_INDEPENDENT_AUDIT_RESOLUTION.md:23-33); **RELEASE_GUIDE.md** — только строка 55.
- **.github/** — grep (совпадений нет), содержимое не читалось (исключение inventory).
- **artifacts/** — только листинги каталогов (содержимое по правилу не читается); **bin/** — листинги root, tor, tg-runtime, tg-ws-proxy, tg-runtime\Lib\site-packages; содержимое sing-box/xray/zapret/openvpn/wintun/geoip/geosite не проверялось.
- **По правилу не читались**: `configs.txt`, `gateway.json`, `*.ovpn`, ключи, `.env`, `PublisherCertificate.cer` (бинарный ресурс).
- **Probe-csproj** (TrustProbe, RecoveryProbe, ComponentAcceptance, RealAppAcceptance, ZapretParity) — не читались (не входили в «tests ×2» задания; пакеты CONC-6/ERR-8).