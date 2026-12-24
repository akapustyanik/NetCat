<!-- пакет SEC-6 · rev-security · 2026-12-11 · completed · дословно из отчёта субагента -->

# Отчёт SEC-6 — rev-security, `src\NetCat.ReleaseTool\Program.cs`

**Область:** единственный файл пакета — CLI-подпись релизов (`init` / `component` / подпись release-пакета), 110 строк, прочитан целиком. Линза — безопасность границ доверия при сборке релизного пакета. Проект вне sln, подсказок анализаторов нет; зависимости читались по факту вызовов (ComponentTrust, ModuleIntegrity.SafeFiles/CheckPath, PackageStagingValidator, PortableUpdate.VerifyAsync/SafePath, ReleaseTrust, PrivateFiles, SignedComponentUpdates.ComponentReleaseBase, JsonSettings) + единственный вызывающий скрипт `scripts\Pack-Portable.ps1`.

**Контекст темы (кратко, что проверено и чисто):** внешних процессов, P/Invoke, IPC, elevate — нет (подпись happens in-proc). Секреты: DPAPI `CurrentUser`-файл вне репозитория или base64 в окружении CI; seed обнуляется в `finally` (`Program.cs:29,62,110`). Ключ↔встроенный публичный ключ сверяются перед подписью (`Program.cs:45,102`); оба ресурса (`NetCat.ComponentPublicKey`, `NetCat.ReleasePublicKey`) указывают на один файл `src/NetCat.Updater/ReleasePublicKey.hex` (`NetCat.Engine.csproj:1`, `NetCat.Updater.csproj:3`) — split-brain ключей нет. Версионная тройка tool↔манифест↔exe проверяется (`Program.cs:70` + `ReleaseTrust.cs:16-20`, `ProductVersion==null` при отсутствии exe даёт throw). Перезапись Output/архива запрещена (`Program.cs:52,105-107`). TOCTOU «хэш→зип» в component-ветке закрыт transitively: `ComponentTrust.VerifyFiles` (`ComponentManifest.cs:54-65`) сверяет папку с манифестом после создания зипа.

## Находки

**SEC-6a | P2 | src\NetCat.ReleaseTool\Program.cs:86-91**
```csharp
    foreach (var entry in zipArchive.Entries)
    {
        var entryPath = entry.FullName.Replace('\\', '/');
        if (!trustedAllowlist.Contains(entryPath))
            throw new InvalidDataException($"Unauthorized file in release ZIP payload: {entryPath}");
    }
```
**Условия возникновения.** ZIP и папка стейджа — два независимых аргумента CLI (`Program.cs:65-66`); содержимое архива никогда не сравнивается ни с папкой, ни с хэшами компонентов: проверяются только пути записей (`:89`), а весь архив хэшируется целиком и привязывается к подписанному манифесту как `Package` (`:94`: `Package = new(Path.GetFileName(archive), Convert.ToHexString(SHA256.HashData(zip)))`). Хэши `Components[].Files` в подписанный манифест попадают из внутреннего манифеста папки (`:69` — `PortableUpdate.VerifyAsync(folder)`). Дивергенция возможна: устаревший/переименованный ZIP, пересборка папки между упаковкой и подписью, ручной вызов инструмента.
**Что сломается.** Подписанный манифест связывает «хэши файлов папки» и «хэш ZIP», но не связывает их друг с другом; расхождение всплывает только на машине пользователя при установке — `ReleaseTrust.VerifyPayloadAsync` (`ReleaseTrust.cs:75,78`) упадёт на «Повреждён подписанный файл»/«В пакете присутствуют неожиданные файлы» уже после публикации релиза. Скрытая ошибка этапа подписи.
**Как опровергнуть.** Показать, что единственный вызов (`scripts\Pack-Portable.ps1:107-114,128`) всегда упаковывает ту же папку через `CreateEntryFromFile` непосредственно перед вызовом инструмента и папка не изменяется между упаковкой и подписью, — тогда на текущем потоке находка ложная (но на границе самого CLI, который принимает любые `<folder> <zip>`, дыра остаётся).

**SEC-6b | P3 | src\NetCat.ReleaseTool\Program.cs:26**
```csharp
        File.WriteAllText(Path.Combine(repo, "src/NetCat.Updater/ReleasePublicKey.hex"), Convert.ToHexString(key.GeneratePublicKey().GetEncoded()) + "\n");
```
**Условия возникновения.** Инвариант «никогда не ротировать ключ молча» (`:19`) держится только на существовании `release-key.dpapi`. Если ключ-файл потерян/удалён (чистая машина без base64-CI, случайное удаление `.netcat-release`), а старый `ReleasePublicKey.hex` в репозитории остался, повторный `init` генерирует новый seed и **безусловно перезаписывает hex** — сравнения со старым hex нет.
**Что сломается.** Пересобранные Updater/Engine встраивают новый публичный ключ: все ранее опубликованные `release-manifest.sig` и подписи компонентов перестают верифицироваться (`ReleaseTrust.cs:32-34`, `ComponentManifest.cs:24-25`) — обновления со старых релизов ломаются, ротация произошла «молча», вопреки комментарии `:19`.
**Как опровергнуть.** Проверить, что перезапись hex проходит через git-коммит с ревью диффа (или что `init` практически никогда не выполняется после потери ключа, а CI всегда даёт ключ через `NETCAT_RELEASE_KEY_BASE64`) — тогда латентно.

**SEC-6c | P3 | src\NetCat.ReleaseTool\Program.cs:12-16**
```csharp
var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
var keyFile = Environment.GetEnvironmentVariable("NETCAT_RELEASE_KEY_FILE") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".netcat-release", "release-key.dpapi");
if (Path.GetFullPath(keyFile).StartsWith(repo + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Private release key must be outside the repository.");
```
**Условия возникновения.** Граница «репозиторий» — kontrolyerный булев control приватного ключа (ключ не должен попасть в git) — вычислена из `AppContext.BaseDirectory` фиксированным подъёмом на 5 уровней. Верно только для стандартной глубины `src\NetCat.ReleaseTool\bin\<cfg>\net8.0-windows\`; при запуске из опубликованной/скопированной сборки другой глубины `repo` указывает не туда.
**Что сломается.** Проверка `:15` молча сверяется с неверной границей (ключ внутри настоящего репозитория может пройти); в `init` путь записи hex (`:26`) строится от того же `repo` — попадёт в несуществующий каталог (loud, но невнятный `DirectoryNotFoundException`) или в неверное место (silent).
**Как опровергнуть.** Проверить все точки входа: единственный вызов — `dotnet run --project src/NetCat.ReleaseTool` (`scripts\Pack-Portable.ps1:128`), стандартная глубина, 5 уровней = корень репозитория; если других сценариев запуска нет — в текущем потоке ложная (латентный sharp edge).

**SEC-6d | P3 | src\NetCat.ReleaseTool\Program.cs:106-107**
```csharp
    using var m = new FileStream(Path.Combine(output, "release-manifest.json"), FileMode.CreateNew); m.Write(bytes); m.Flush(true);
    using var sig = new FileStream(Path.Combine(output, "release-manifest.sig"), FileMode.CreateNew); sig.Write(signer.GenerateSignature()); sig.Flush(true);
```
**Условия возникновения.** Пара «манифест+подпись» пишется двумя независимыми `CreateNew` без транзакции: любой сбой между ними (отказ диска, краш, блокировка антивирусом, исключение `GenerateSignature`) оставляет сироту — `release-manifest.json` без `.sig` (или обрезанный json).
**Что сломается.** Повторный запуск в тот же каталог падает на `:106` («already exists») — переподпись возможна только после ручного удаления сироты; при публикации есть риск унести подписанный json без sig (или sig без json) как готовый релиз.
**Как опровергнуть.** Показать, что промежуточное состояние недостижимо (каталог всегда на локальном диске, Between `:106` и `:107` нет падающих операций), либо что ручной разбор сироты — принятая часть дизайн-контракта «No overwrites» (`:105`).

**SEC-6e | P3 | src\NetCat.ReleaseTool\Program.cs:67-68**
```csharp
var trustedAllowlist = PackageStagingValidator.BuildTrustedAllowlist(folder);
PackageStagingValidator.Validate(folder, trustedAllowlist);
```
**Условия возникновения.** Оба вызова опираются на независимый канонический инвентарь `PackageComponentAllowlist.json`, у которого fail-open: `isApprovedComponent = approved.Count == 0 || approved.Contains(...)` (`PackageStagingValidator.cs:162`) и `if (approved.Count > 0 && ...)` (`:226`) — при пустом/отсутствующем наборе независимая сверка компонента включается сама собой отключается, и манифест становится самоореферерирующимся (allowlist строится из того же манифеста).
**Что сломается.** Ничего не падает — контроль границы молча слабеет: файл произвольного состава, заявленный внутренним манифестом, проходит валидацию стейджа и подписания; остаются только расширения/имена и `Owns()`-проверки (`PortableUpdate.cs:45`).
**Как опровергнуть.** Проверить, что ресурс всегда непуст: `PackageComponentAllowlist.json` в репозитории заполнен (прочитаны строки 1-30 — ~100 записей) и встраивается в Engine (`NetCat.Engine.csproj:1`) — тогда в текущей сборке fail-open не срабатывает, находка латентная (срабатывает только при пустом JSON).

**SEC-6f | P3 | src\NetCat.ReleaseTool\Program.cs:13-14,20**
```csharp
var keyFile = Environment.GetEnvironmentVariable("NETCAT_RELEASE_KEY_FILE") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".netcat-release", "release-key.dpapi");
```
и строка 20:
```csharp
    PrivateFiles.ProtectDirectory(Path.GetDirectoryName(keyFile)!);
```
**Условия возникновения.** `NETCAT_RELEASE_KEY_FILE` — относительный путь (голое имя файла или пустая строка: `??` ловит только `null`). Проверка `:15` использует `GetFullPath(keyFile)` (от CWD), а `:20` — сырой `keyFile`: для голого имени `Path.GetDirectoryName` возвращает `""`, и `ProtectDirectory("")` (`PrivateFiles.cs:8`) защищает не выделенный каталог, а CWD, перезаписывая его ACL (`SetAccessControl` с `SetAccessRuleProtection(true,false)` — `PrivateFiles.cs:13,22`).
**Что сломается.** Ключ ложится в CWD, а произвольный внешний каталог (CWD) получает «приватный» ACL только для CurrentUser+SYSTEM с отключённым наследованием — побочный эффект не там, где задумано; при пустом значении env-переменной инструмент падает непонятно где-то дальше.
**Как опровергнуть.** Показать, что оператор/CI всегда задаёт абсолютный путь или не задаёт переменной вовсе (единственный потребитель — проверка в `scripts\Pack-Portable.ps1:14`, там же используется дефолтный путь) — тогда ложная в текущем потоке.

**SEC-6g | P3 | src\NetCat.ReleaseTool\Program.cs:88-90** (асимметрия — `:54`)
```csharp
        var entryPath = entry.FullName.Replace('\\', '/');
        if (!trustedAllowlist.Contains(entryPath))
            throw new InvalidDataException($"Unauthorized file in release ZIP payload: {entryPath}");
```
**Условия возникновения.** ZIP, созданный `ZipFile.CreateFromDirectory` (как в собственной ветке `component` того же файла — `:54`, и в `scripts\Pack-Candidate25-VmInput.ps1:31`), содержит записи-каталоги с завершающим `/` (`modules/`, `metadata/`); в `trustedAllowlist` их нет (только пути файлов: `AllowedRootFiles` + файлы манифеста, `PackageStagingValidator.cs:209-228`).
**Что сломается.** Проверка записей отклоняет записи-каталоги («Unauthorized file in release ZIP payload: modules/») — релизный ZIP, упакованный естественным для репозитория способом, отвергается инструментом; контракт формы ZIP нигде не объявлен (usage `:65` молчит), и своя ветка `component` (`:54`) самаproduces ZIP другой формы, чем принимает main-ветка.
**Как опровергнуть.** Показать, что релизный ZIP всегда производился только циклом `CreateEntryFromFile` без записей-каталогов (`scripts\Pack-Portable.ps1:109-113`) иother producer не anticipated — тогда в текущем потоке ложная (латентная).

## Не прочитано

- **Назначено пакетом SEC-6:** прочитано полностью — `src\NetCat.ReleaseTool\Program.cs` (1-110) и `NetCat.ReleaseTool.csproj`.
- **Контекст (вне пакета, читался точечно):** `.review\coverage.md`, `.review\audit-context\MAP.md`; `ComponentManifest.cs` (весь), `ModuleIntegrity.cs` (весь), `PackageStagingValidator.cs` (весь), `ReleaseTrust.cs` (весь), `PortableUpdate.cs` (весь), `PrivateFiles.cs` (весь), `SignedComponentUpdates.cs` (1-60), `Models.cs` (210-235, только JsonSettings), `scripts\Pack-Portable.ps1` (весь), `Directory.Build.props`, строки csproj Engine/Updater (grep), `PackageComponentAllowlist.json` (1-30).
- **Не читались (другим пакетам / не по теме):** `SignedComponentUpdates.cs` 61+; остальное тело `PackageComponentAllowlist.json`; скрипты UPD-2 (`Build-Release.ps1`, `Sign-Release.ps1`, `Write-PackageManifest.ps1` и др.); остальные файлы Updater/Engine/Core/UI/Network/tests; `artifacts/`, `docs/`, `configs.txt` (по правилу).