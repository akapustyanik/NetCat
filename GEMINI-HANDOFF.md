# GEMINI-HANDOFF — NetCat: независимый аудит и завершение

Дата передачи: 2026-12-24 (MSK). Предыдущий исполнитель: Qwen4 (DeepSeek Harness). Получатель: Gemini.
Основание: пользователь остановил разработку и передаёт проект на **независимый аудит и завершение** незавершённых задач.

Обозначения статусов по всему документу: **[ПОДТВЕРЖДЕНО]** — проверено на живом состоянии/артефактах; **[ГИПОТЕЗА]** — правдоподобно, но не доказано; **[НЕ ПРОВЕРЕНО]** — требует испытания.

---

## 0. Что читать первым

1. Этот файл целиком (~15 минут).
2. `.review/CLAUDE-BRIEF.md` и `.review/DECISIONS.md` — корпус ревью (в Git, ветка `handoff/pre-audit-20261224`).
3. `artifacts/failclosed-wfp/journal.md` — журнал WFP-исследований E36–E40 (на диске, gitignored; см. §12).
4. Раздел «Незавершённые задачи» (§9) — ваш план работ; «Известные риски» (§8) — что не повторять и где мины.

Не начинайте с кода — сначала сверьтесь с §8.3 (закрытые исследования, которые нельзя повторять).

## 1. Что такое NetCat

Portable Windows-приложение (WPF, .NET 8) — сетевой клиент, объединяющий: VPN (sing-box/Xray), маршрутизацию по приложениям/доменам/IP через TUN, Zapret (обход DPI), OpenVPN, Tor (встроенный), Telegram WS-proxy, управление подписками, автозапуск, трей, подписанное автообновление. Работает с правами администратора. Ключевой принцип — **fail-closed**: при падении туннеля интернет закрывается, а не течёт в открытом виде.

## 2. Архитектура и структура проекта

| Каталог | Назначение |
|---|---|
| `src/NetCat.Core` | Настройки (`AppSettings`, `Profile`, `PriorityItems`), модели, доверие исполняемых файлов (`WindowsExecutableTrust`), `SettingsMigration`, ResourceManager, русские метки |
| `src/NetCat.Engine` | Доверие компонентов: `ComponentManifest`, `ModuleIntegrity`, `PackageStagingValidator`, `TorBundleTrust` (точный набор из 16 файлов), `ReviewedPackageHistory`, `TrustedModules/TrustedRuntimes/TrustedTor.json`, `ComponentPublicKey.hex`, `SingBoxConfig` |
| `src/NetCat.Network` | Шлюзы (`GuardedDirect/VpnGateway`, `OpenVpnGateway`), `RouterService`, `RuntimeCoordinator`, `NetworkRecovery`, `StuckDialDetector/Watchdog`, `ZapretService/Probes`, `PortStartup`, **`FailClosedGuard` (netsh-реализация — точка интеграции P0.4)** |
| `src/NetCat.UI` | WPF: `MainViewModel`, `MainWindow`, темы, `ColorPicker`, `ProcessPicker` |
| `src/NetCat.Updater` | `PortableUpdate` (application-only vs полный набор модулей), `ModuleUpdater` (`SelectNetCatRelease`), проверки подписи |
| `src/NetCat.UpdateWorker`, `src/NetCat.ReleaseTool` | Воркер обновления; инструмент сборки релизов |
| `tests/` | `NetCat.Tests` (юнит-набор, 2397 тестов) + пробники/приёмка: `ComponentAcceptance`, `LifetimeProbe`, `RealAppAcceptance`, `RecoveryProbe`, `TrustProbe`, `VmAcceptance`, `ZapretParity`, `Verification` |
| `tools/WfpPrototype`, `tools/WfpProbe` | WFP fail-closed прототип (P0.1) и сетевой пробник (tcp/dns) |
| `scripts/` | Сборка/релиз/деплой/верификация: `Build-Release.ps1` (с подписью), `Sign-Release.ps1`, `Write-PackageManifest.ps1`, `Pack-Portable.ps1`, `Fetch-OfficialModules.ps1`, `scripts/verification/*` |
| `docs/releases/*.md` | Примечания к релизам v1.0.0–v1.0.3, v1.0.6, v1.1.0, v1.1.1 |
| `.review/` | Корпус ревью: `CLAUDE-BRIEF.md`, `DECISIONS.md`, `findings/` (~530 находок), `queue.md`, `FIX-LOG.md`, эксперименты `task-*`. Бинарные `altbin/` в Git не попали (пересобираемы; исключены `.gitignore`) |
| `.opencode/`, `design/`, `NetCat-Android-Planning/`, `.prio-design/` | Ревью-агенты/скиллы; концепты интерфейса; план Android-порта; дизайн контура приоритизации |
| `artifacts/` | Локальные доказательства (gitignored, на диске): кандидаты, `.trx`, `update-migration/`, `failclosed-wfp/journal.md` |

## 3. Состояние Git на момент передачи **[ПОДТВЕРЖДЕНО]**

- **Ветка `handoff/pre-audit-20261224`**, коммит `56d72bf` «checkpoint: preserve all in-progress work before Gemini audit handoff» — содержит **все** текущие изменения, включая untracked (928 файлов против базы `a734681`). Рабочее дерево чистое.
- База: `a734681` (`codex/servers`, 2026-12-12). `origin/main` = `d876f26` (tag `v1.0.5`, публичный релиз).
- **Worktree** `.worktrees/tor-auto-audit-20261223` → ветка `audit/tor-auto-budget-webtunnel-20261223`, коммит `24bc4e4` (WIP этого аудита, 185 файлов, сохранён и закоммичен).
- Обе ветки запушены на `origin` (github.com/akapustyanik/NetCat): `refs/heads/handoff/pre-audit-20261224` = `56d72bf`, `refs/heads/audit/tor-auto-budget-webtunnel-20261223` = `24bc4e4` (проверено `git ls-remote`).
- Worktree `artifacts/yadro-20261220/snapshot` → `codex/pre-yadro-20261220` (`0120c42`, также на origin). Устаревшая регистрация temp-worktree (`b435190`, prunable) prune-нута.
- `.gitignore` дополнён: `/configs.txt` (URL подписок с токенами — секрет, только локально), `.worktrees/`, `.review/*/altbin/`, `tools/**/bin/`; раз-игнорены release notes v1.0.3/v1.0.6/v1.1.0/v1.1.1.
- Секреты вычищены перед коммитом: пароль VM11 во всех файлах коммита заменён на плейсхолдер `<VM11_PASSWORD>` (13 файлов); скан индекса подтвердил 0 вхождений пароля и 0 token-URL.

## 4. Сборка и тестирование **[ПОДТВЕРЖДЕНО]**

- SDK: `global.json` → 8.0.425, `rollForward=latestMajor` (хост-SDK 10.0.400 работает).
- `dotnet restore NetCat.sln`; `dotnet build NetCat.sln -c Release`.
- Тесты (как CI, `.github/workflows/ci.yml`):
  `dotnet test NetCat.sln -c Release --no-restore -warnaserror --filter "Category!=ExternalTorAcceptance&Category!=LocalSignedTorAcceptance"`
- Последний прогон: **2397 passed / 0 failed / 0 skipped** (кандидат torfix2-20261224, 2026-12-24; `.trx` локально в `artifacts/`).
- WFP-прототип: `dotnet build tools\WfpPrototype\WfpPrototype.csproj -c Debug` → 0 ошибок/предупреждений (хост). Режимы запуска: `selfcheck|smoke|install|uninstall|status|hold|diag`.
- `WfpProbe` запускать **напрямую как EXE** (не через `dotnet` — иначе WFP app-id будет `dotnet.exe`, а не пробника).

## 5. Изменения текущего этапа (база `a734681` → `56d72bf`) **[ПОДТВЕРЖДЕНО по diff/артефактам]**

~188 отслеживаемых файлов изменено (+11.7k/−2k строк) и ~740 новых. Основные направления:

1. **WFP fail-closed (P0.1 завершён)**: `tools/WfpPrototype` (`Native.cs` — P/Invoke/структуры/константы WFP; `WfpPolicy.cs` — менеджер Install/Uninstall/ProbeByKey; `Program.cs` — режимы) и `tools/WfpProbe`.
2. **Исправления автоподключения Tor → кандидат 1.1.1** (`torfix2-20261224`): встроенный проверенный список мостов WebTunnel, построчная валидация мостов (≤64), резерв 2 минуты для финальной стадии каскада, YamlDotNet 16.3.0→18.1.2 (GHSA-r5w3-c3gf-w53h), `webtunnel-client.exe` в наборе Tor, полный набор модулей для хопа 1.1.0→1.1.1.
3. **Обновление интерфейса**: `AppearancePreference`, `ThemePalette`, `InterfaceScalePreference`, `ColorPicker`; концепты в `design/`; ветка `codex/pre-yadro-20261220` — «checkpoint before the interface refresh».
4. **Конвейер релиза**: `Build-Release.ps1` интегрировал `Sign-Release.ps1` (исправление UPD-2a); `RELEASE_GUIDE.md` — раздел «Переход с NetCat 1.0.5».
5. **Автообновление 1.0.5→1.0.6→1.1.0**: специальные случаи в `PortableUpdate.cs` / `ModuleUpdater.cs` (§10); миграция проверена на VM (§10).
6. **Тесты**: +153 новых тестовых файла в `NetCat.Tests` (итого 2397).
7. **Корпус ревью** `.review/` и планы/отчёты `docs/superpowers/` (в Git).
8. **StuckDial watchdog** (в базе `a734681`: детектор, wiring, принудительный рестарт основного маршрутизатора).

## 6. Исправленные дефекты и первопричины **[ПОДТВЕРЖДЕНО, если не иное указано]**

| Дефект | Первопричина | Исправление | Проверка |
|---|---|---|---|
| Автоподключение Tor не срабатывает | Стадия WebTunnel пропускалась при отсутствии мостов в профиле | Встроенный проверенный снимок мостов (The Tor Project); каскад Obfs4→WebTunnel→Meek доводится до результата | torfix2, 2397 тестов |
| Каскад не доходил до результата | Исчерпание временного бюджета предыдущими стадиями обрывало финальную попытку | Резерв 2 минуты для финальной стадии; сообщение о готовности до броска исключения | torfix2 |
| Недействительные строки мостов в profiles.json | Отсутствие валидации | Построчная валидация, отбрасывание недействительных, ≤64 моста на профиль | torfix2 |
| Уязвимость YamlDotNet GHSA-r5w3-c3gf-w53h | Версия 16.3.0 (некорректная обработка YAML в подписке) | 18.1.2 | torfix2 |
| WebTunnel-транспорт не работал | torrc ссылался на отсутствовавший `webtunnel-client.exe` | Добавлен в набор Tor (Expert Bundle 16.0.4) | torfix2 |
| Хоp 1.1.0→1.1.1 ломал инвентарь Tor | application-only хоp оставлял старый состав модуля Tor | Полный набор модулей для этого хопа (`PortableUpdate`) | migration trx 150/0/0 |
| UPD-2a: цикл самообновления приложения ломал `RequireSamePublisher` | Конвейер не вызывал `Sign-Release.ps1`; постфактум-подпись меняет хэш EXE (манифест устаревает) | Подпись интегрирована в `Build-Release.ps1` (строки 34, 46) | Код в `56d72bf`; полный цикл на двух доверенно подписанных EXE — TODO (§9) |
| E40: тест ребута изначально FAIL | См. §8.3: гипотезы опровергнуты; add-time persistence работает; повторные прогоны 2/2 GREEN | — | Причина исходного FAIL не установлена: **[ГИПОТЕЗА]** методология/состояние VM |
| Stuck-dial → маршрутизатор не восстанавливался | Watchdog не форсировал рестарт основного маршрутизатора | `a734681` (в базе) | Коммиты `3f991be`, `2241c6b`, `75dc480`, `a734681` |

## 7. Результаты реальных испытаний (P0.1, VM11, 2026-12-24)

**[ПОДТВЕРЖДЕНО]** (журнал E36–E40 + повторная проверка после журнала):
- **Add-time persistence работает**: сразу после install все объекты (provider, sublayer, фильтры block/permit) присутствуют в registry WFP; после uninstall — чисто (все 6 ключей → 0 ссылок, `netsh wfp show filters`).
- **2/2 `Restart-VM -Force` подряд — GREEN**: объекты выживали ребут.
- **Cleanup CLEAN**: после uninstall сеть восстановлена (ping шлюза, DNS-резолв, TUN-маршруты в исходном виде).
- WFP-блок проявляется как `WSAEACCES` (отказ в доступе, не таймаут) — fail-closed видим приложению.
- Permit-ключ детерминированно выводится из пути EXE: `SHA256(layerGuid|"D"|" + lower(exe))`, первые 16 байт + биты version/variant. Проверено: allowed-probe → `8e000924-b0b9-4567-9ed8-11ec5296fc47` (V4) / `bd1417f2-c516-428d-9d2b-48dc010ffca1` (V6).
- Layer GUID: V4 `c38d57d1-05a7-4c33-904f-7fbceee60e82`; V6 `4a72393b-319f-44bc-84c3-ba54dcb3b6b4`.

**[ГИПОТЕЗА]**: расхождение E40 (первоначальный FAIL) vs последующие PASS — не код (mtimes/git идентичны между прогонами); остаётся методология/состояние VM. Закрепить/опровергнуть в P0.3.

**[НЕ ПРОВЕРЕНО]**: P0.2 (DNS/LAN) и P0.3 (поведение под фильтрами) на живых машинах не испытывались; интеграция в `NetCat.Network` не начиналась.

## 8. Известные архитектурные риски

1. **ALE_APP_ID — это путь, не аутентичность бинарника** **[ПОДТВЕРЖДЕНО]**: подмена EXE по тому же пути сохраняет permit (поверхностная атака); проверки доверия (`WindowsExecutableTrust`) должны остаться. → проверить в P0.3 (подмена EXE).
2. **Системный DNS делегирован Dnscache (svchost.exe)** **[ПОДТВЕРЖДЕНО, E39]**: permit на приложение не ловит системный DNS; permit на svchost слишком широк. Дизайн — с резолвером sing-box. → P0.2.
3. **Не повторять опровергнутые гипотезы E40–E41** **[ПОДТВЕРЖДЕНО как закрытые]**: значение флага, serviceName, BFE-timing race, marshaling структур — всё закрыто E37–E41. Исходный FAIL E40 остаётся необъяснённым — перепроверить persistence чистой методологией в P0.3.
4. **BFE — protected service** **[ПОДТВЕРЖДЕНО]**: `Restart-Service BFE -Force` → «Не удалось открыть службу»; пользователь запретил принудительно отключать BFE. Защита не должна зависеть от рестарта BFE.
5. **Исчезновение TUN / смена маршрута при активном соединении** — поведение под фильтрами не испытано. → P0.3.
6. **Миграция netsh (`FailClosedGuard`) → WFP (P0.4)**: защита должна устанавливаться ДО изменения маршрутов; переживать падение Tor/sing-box/TUN/NetCat; Dispose отдельного компонента не должен снимать защиту.
7. **Релизный контур**: SmartScreen-репутация, доверенная подпись с постоянным издателем; self-signed не помогает. Полный цикл обновления на двух доверенно подписанных EXE — TODO.
8. **Старые тестовые сборки (7 компонентов) не принимают пакеты 1.0.6+ (9 компонентов)** — переход с них требует ручного запуска EXE из новой папки (RELEASE_GUIDE:97).

## 9. Незавершённые задачи (порядок выполнения)

- **P0.2 — DNS/LAN**: дизайн с резолвером sing-box; без unrestricted svchost; без хардкода адресов сети пользователя (`WfpPolicyOptions.PermitLan` пока только объявлен). Испытания на VM11.
- **P0.3 — поведенческие испытания**: enum всех объектов (`FwpmProviderEnum0`/`SubLayerEnum0`/`FilterEnum0`), независимое наблюдение, существующие TCP/UDP до фильтров, смена маршрута при активном соединении, исчезновение TUN, подмена EXE, обновление permit-списка, аварийное прерывание install/uninstall, отсутствие устаревших permit-фильтров; перепроверка persistence после ребута чистой методологией (закрыть вопрос E40).
- **P0.4 — интеграция в `NetCat.Network`**: заменить netsh-`FailClosedGuard` на WFP; защита ДО изменения маршрутов; переживает падение Tor/sing-box/TUN/NetCat; Dispose компонента не снимает защиту; реальные испытания на VM11; затем канонический single-file кандидат + Git commit + SHA256 + краткий отчёт.
- **Публикация 1.1.1** (кандидат готов: `torfix2-20261224`, 2397/0/0) — после аудита, по запросу пользователя (§10.4).
- **Полный цикл обновления на двух доверенно подписанных EXE** (RELEASE_GUIDE:99).
- **Архитектурный переход от административного UI к отдельному привилегированному сервису** — открытая работа (RELEASE_GUIDE:99).
- **Независимый аудит** (ваша основная задача): ревью `.review/CLAUDE-BRIEF.md`, `DECISIONS.md`, `findings/`, кода и тестов; подтверждение или опровержение выводов §6–§8.

## 10. Автообновление 1.0.5 → 1.0.6 → 1.1.0 (→ 1.1.1)

**Проблема** **[ПОДТВЕРЖДЕНО по коду и RELEASE_GUIDE]**: обновлятор 1.0.5 читает `/releases/latest` и понимает старый формат пакета; напрямую на 1.1.0 он перейти не мог (новый формат: отдельный обновлятор, 9 компонентов включая geoip/geosite, поле `Updater` в манифесте, изменённый набор Tor).

**Решение (реализовано, опубликовано, проверено)**:
1. Промежуточная **1.0.6** — совместима с обновлятором 1.0.5; опубликована как стабильная с меткой **Latest** (GitHub `/releases/latest` → `v1.0.6`, проверено API 2026-12-24).
2. **1.1.0** опубликован с `make_latest=false` + отдельный подписанный EXE обновлятора (`NetCat.Updater-v1.1.0-win-x64.exe`); Latest остаётся на 1.0.6.
3. Код: `ModuleUpdater.SelectNetCatRelease` — при `installedVersion == "1.0.6"` явно выбирает `v1.1.0` из списка стабильных выпусков; `PortableUpdate.PrepareAsync` — для хопа 1.0.6→1.1.0 (и 1.1.0→1.1.1) принудительно `applicationOnly=false` (полный набор модулей), иначе проверка инвентаря `TorBundleTrust` (точные 16 файлов) падает.

**Проверка** **[ПОДТВЕРЖДЕНО, артефакты локально в `artifacts/update-migration/final/verification/`, gitignored]**:
- `final-release-1.0.6-verification.json`: исторический верификатор **1.0.5 принял пакет 1.0.6** (9 компонентов, 530 файлов, SHA256 `889C5602…` совпадает с опубликованным ZIP).
- `vm-migration-result-final.json`: на VM отработана цепочка 1.0.5→1.0.6→1.1.0 (полный набор: geoip, geosite, sing-box v1.14.10, tor 0.4.9.18, xray v26.11.9) + fixture 1.1.1.
- `updater-migration-verified.trx`: **150 passed / 0 failed / 0 skipped**.
- `vm-stable-smoke-final.json`: smoke 1.1.0 — `SignedExeHashMatched`, изолированный старт exit 0.
- Публично: v1.0.6 и v1.1.0 (оба 2026-12-21), v1.0.5 = `origin/main` (tag, 2026-10-12). **1.1.1 — кандидат, не опубликован** (только notas `docs/releases/v1.1.1.md`).

**Канонический процесс публикации** (RELEASE_GUIDE.md): сборка → тест EXE → доверенная подпись `scripts/Sign-Release.ps1` → манифест `scripts/Write-PackageManifest.ps1 -RequireSignature` → ZIP `scripts/Pack-Portable.ps1` → SHA-256 ZIP → draft release через `gh release create`. Не публиковать без явной просьбы пользователя.

## 11. VM11 и доступ **[ПОДТВЕРЖДЕНО, проверено 2026-12-24]**

- VM11 (`WIN-7I3AC7OTADD`, Windows 11 Pro build 26200), Hyper-V, elevated PowerShell Direct.
- Учётные данные: `%LOCALAPPDATA%\NetCat-Test\vm11-audit-credential.xml` (`Import-Clixml`; пользователь `astra`; пароль — в Clixml и в журнале, строка 27; в Git не попадает). В старых заметках (queue.md, 12-12) гость назывался `WIN-FRTBKLG2DFA` — актуальное имя выше.
- Текущее состояние: **WFP CLEAN**, сеть в исходном виде (Ethernet 192.168.1.117, GW/DNS 192.168.1.1; NetCat-TUN 172.29.255.1; default route через TUN), **NetCat запущен** (задача `NetCatYadro` = Ready, sing-box ×2).
- На диске гостя: `C:\NetCatTest\wfp\` — WfpPrototype; `C:\NetCatTest\probe\` — WfpProbe (+ копии `allowed\`, `denied\`).
- Деплой файлов: `Copy-VMFile` не перезаписывает и принимает только `-FileSource Host:` — сначала `Remove-Item` цели на VM, потом `Copy-VMFile -Name VM11 -FileSource Host -SourcePath <host> -DestinationPath <guest> -CreateFullPath`.
- Ребут: `Restart-VM -Name VM11 -Force`; опрос `Get-VM State` + `Invoke-Command` ping до 4 минут.

## 12. Журналы и доказательства

- `artifacts/failclosed-wfp/journal.md` — журнал WFP-исследований (**E36–E40**; E41 не записана — её гипотезы опровергнуты и закрыты, см. §8.3). На диске, gitignored; содержит учётные данные VM — не копировать в Git.
- `artifacts/update-migration/final/verification/` — верификация миграции обновления (§10).
- `artifacts/NetCat-torfix2-20261224-test-results/*.trx` — 2397/0/0 (2026-12-24); `artifacts/NetCat-1.1.0-test-results/` — 2362/0/0.
- `.review/CLAUDE-BRIEF.md`, `.review/DECISIONS.md`, `.review/findings/` — корпус ревью (в Git).
- `docs/superpowers/plans|reports|specs/` — планы и отчёты работ (в Git).

## 13. Последний проверенный кандидат **[ПОДТВЕРЖДЕНО]**

- **`NetCat-torfix2-20261224` — кандидат 1.1.1** (исправления автоподключения Tor), тесты **2397/0/0** (2026-12-24). Локально: `artifacts/NetCat-torfix2-20261224/` (+ `-test-results`), gitignored. Notas = `docs/releases/v1.1.1.md`.
- Публичные: **v1.0.6** (GitHub Latest, мост для 1.0.5), **v1.1.0** (опубликован, не Latest), **v1.0.5** (`origin/main`, tag).

## 14. Ограничения (от пользователя)

- Не активировать экспериментальные фильтры на основном ПК; не блокировать управляющее соединение агента (PowerShell Direct безопасен).
- Не выгружать Qwen4, не перезапускать Strata/llama-swap/nginx, не менять sampling.
- Не повторять завершённые исследования (§8.3); не создавать новые инструменты без необходимости; не подгонять тесты; финальная верификация перед claim.
- После 3 неудачных гипотез — сменить метод; не прятать ошибки за юнит-тестами.
- Не публиковать релиз без явной просьбы.
- Не класть пароли/API-ключи в Git и документацию (учётные данные VM11 — только путь).
- Запрещено принудительно отключать/перезапускать BFE.
- Общение с пользователем — на русском; отчёты компактные.