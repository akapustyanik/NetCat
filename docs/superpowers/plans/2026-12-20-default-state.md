# Стандартное состояние «из коробки» — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Изменить дефолты AppSettings так, чтобы свежая установка NetCat имела: VPN выкл, TUN вкл, YouTube/Discord «Через Zapret» (компонент Zapret выкл, включается только пользователем), режим «Весь трафик», переключатели поведения выкл, и ничего не автозапускается при первом старте.

**Architecture:** Только инициализаторы полей в `src/NetCat.Core/Models.cs` (AppSettings/DesiredRuntimeState). Логика reconcile/стартапа не меняется: при RestoreConnectionsOnStartup=false приложение при старте ничего не поднимает. Безопасность «Global без VPN» уже обеспечена SingBoxConfig (fallback=direct при main==null) — пинится тестом.

**Tech Stack:** .NET 8 / WPF, xunit (tests/NetCat.Tests), PowerShell (build/deploy), Hyper-V VM11.

**Spec:** `docs/superpowers/specs/2026-12-20-default-state-design.md`

## Global Constraints

- **Никаких git-коммитов** (рабочее дерево dirty ~462 файлов — это нормально). Вместо commit-шагов — проверка состояния файлов на диске.
- Не трогать: логику reconcile/стартапа (App.xaml.cs:172-175), Zapret-стратегии, RuleDragController.cs и DnD-часть MainWindow.xaml (отдельная задача), Tor-код (зона агента).
- Хостовый NetCat PID 13444 не перезапускать.
- VM11: creds astra/<VM11_PASSWORD> (или `Import-Clixml "$env:LOCALAPPDATA\NetCat-Test\vm11-audit-credential.xml"`), запуск через scheduled task, diagnostic.log читать с `-Encoding UTF8`.
- Tasks 3–4 выполнять ПОСЛЕ отчёта Tor-агента (ses_d6f40765dffek7jMZxytTpCrBB), чтобы интеграционная сборка включила и Tor-фикс.

## Review Focus

- Сохранённые настройки пользователя не должны перезаписываться новыми дефолтами при загрузке (дефолты заполняют только отсутствующие поля) — Task 1, тест `SavedValues_AreNotOverwrittenByNewDefaults`.
- Режим Global при выключенном VPN должен маршрутизировать final=direct (интернет есть, нет чёрной дыры) — Task 1, тест `GlobalWithoutProfile_RoutesFinalDirect`.
- SettingsMigration связывает Global→Fallback=Vpn; с новым дефолтом Mode=Global Fallback станет Vpn автоматически — поведение должно сохраниться (UI-подпись «Без совпадения → Через VPN» при VPN выкл может сбивать с толку, display-only, не в scope) — Task 1, тест `Migration_GlobalSetsFallbackToVpn`.
- TUN-переключатель вкл, но туннель не активен до действия пользователя — это желаемое поведение (решение пользователя) — Task 4, ручная проверка в VM.
- Сброс состояния в VM только после бэкапа; старый процесс NetCat должен быть остановлен ДО удаления файлов (иначе пересоздаст state при выходе) — Task 4, порядок шагов.

---

### Task 1: Тесты дефолтов (TDD red)

**Files:**
- Create: `tests/NetCat.Tests/DefaultStateTests.cs`
- Read (ориентир): `tests/NetCat.Tests/Build05Tests.cs` (usings, сигнатура SingBoxConfig.Build), `src/NetCat.Core/SettingsStore.cs` (опции JSON-десериализации settings)

**Interfaces:**
- Consumes: `AppSettings`, `DesiredRuntimeState`, `SettingsMigration.Apply(AppSettings)`, `SingBoxConfig.Build(...)` — существующие API.
- Produces: тестовый файл `DefaultStateTests`, на который ссылается Task 2.

- [ ] **Step 1: Написать тесты (должны упасть на 5 изменяемых дефолтах)**

```csharp
using NetCat.Core;
using NetCat.Engine;
using System.Text.Json;
using Xunit;

namespace NetCat.Tests;

public sealed class DefaultStateTests
{
    [Fact]
    public void FreshSettings_HaveAgreedOutBoxDefaults()
    {
        var s = new AppSettings();
        Assert.Equal(ServiceRoute.Zapret, s.Discord);   // было Vpn
        Assert.Equal(ServiceRoute.Zapret, s.YouTube);   // пин: уже Zapret
        Assert.Equal(RoutingMode.Global, s.Mode);       // было Rules
        Assert.False(s.MinimizeToTray);                 // было true
        Assert.False(s.RestoreConnectionsOnStartup);    // было true
        Assert.Equal(false, s.Autostart);               // было null
        Assert.True(s.Tun);                             // пин: уже true
    }

    [Fact]
    public void FreshDesiredState_VpnOffTunOn()
    {
        var d = new DesiredRuntimeState();
        Assert.False(d.MainVpnEnabled); // пин
        Assert.True(d.TunEnabled);      // пин
    }

    [Fact]
    public void Migration_GlobalSetsFallbackToVpn()
    {
        var s = new AppSettings();
        SettingsMigration.Apply(s);
        Assert.Equal(RoutingMode.Global, s.Mode);
        Assert.Equal(RouteTarget.Vpn, s.Fallback); // связка сохраняется
    }

    [Fact]
    public void SavedValues_AreNotOverwrittenByNewDefaults()
    {
        // Десериализация с пропущенными полями: сохранённое выигрывает, дефолты — только для отсутствующих.
        // Использовать те же JsonSerializerOptions, что и путь загрузки settings в SettingsStore
        // (прочитать SettingsStore.cs; если enum-строки не поддерживаются — брать bool-поле).
        var s = JsonSerializer.Deserialize<AppSettings>("""{"Tun":false}""");
        Assert.NotNull(s);
        Assert.False(s!.Tun);                              // сохранённое значение выигрывает
        Assert.Equal(RoutingMode.Global, s.Mode);          // отсутствующее → новый дефолт
        Assert.False(s.MinimizeToTray);                    // отсутствующее → новый дефолт
    }

    [Fact]
    public void GlobalWithoutProfile_RoutesFinalDirect()
    {
        var s = new AppSettings { Mode = RoutingMode.Global };
        // Сигнатуру и usings скопировать с вызова в Build05Tests.cs (profile=null, openvpn=null, tun=false)
        var config = SingBoxConfig.Build(s, new("Ethernet", 1, "192.168.1.2", "192.168.1.1", []), null, null, false);
        Assert.Equal("direct", config["route"]!["final"]!.GetString());
    }
}
```

- [ ] **Step 2: Запустить тесты — ожидаем FAIL на изменившихся дефолтах**

Run: `dotnet test tests/NetCat.Tests --filter DefaultStateTests`
Expected: FAIL — `FreshSettings_HaveAgreedOutBoxDefaults` (Discord/Mode/MinimizeToTray/Restore/Autostart), `SavedValues_AreNotOverwrittenByNewDefaults` (Mode/MinimizeToTray), возможно `Migration_GlobalSetsFallbackToVpn`. Пин-тесты (DesiredRuntimeState, final=direct, YouTube/Tun) проходят сразу. Если не компилируется — поправить usings/сигнатуру по Build05Tests.cs (это не меняет замысел тестов).

- [ ] **Step 3: Проверка состояния дисков (вместо коммита)**

Убедиться, что `tests/NetCat.Tests/DefaultStateTests.cs` сохранён и тестовый прогон запускался (вывод сохранён в логе сессии).

### Task 2: Изменить дефолты (TDD green)

**Files:**
- Modify: `src/NetCat.Core/Models.cs` (строки ~142, ~148, ~150, ~152, ~206)

**Interfaces:**
- Consumes: `DefaultStateTests` из Task 1.
- Produces: дефолты AppSettings, на которые опирается Task 4 (свежий профиль в VM).

- [ ] **Step 1: Внести 5 изменений инициализаторов в Models.cs**

```csharp
private RoutingMode _mode = RoutingMode.Global;                    // ~L142 (было без инициализатора)
private ServiceRoute _discord = ServiceRoute.Zapret;               // ~L148 (было Vpn)
private bool? _autostart = false;                                  // ~L150 (было null)
private bool _restoreConnectionsOnStartup = false;                 // ~L152 (было true)
private bool _minimizeToTray = false;                              // ~L206 (было true)
```

Ничего более не менять (ZapretEnabled остаётся false в DesiredRuntimeState; YouTube/Tun уже верные).

- [ ] **Step 2: Запустить тесты — ожидаем PASS**

Run: `dotnet test tests/NetCat.Tests --filter DefaultStateTests`
Expected: PASS (5/5).

- [ ] **Step 3: Прогнать затронутые соседние тесты**

Run: `dotnet test tests/NetCat.Tests --filter "SettingsMigration|PrioritySettings"` (или весь NetCat.Tests, если быстро)
Expected: PASS. Если существующие тесты зафиксировали СТАРЫЕ дефолты (Rules/Vpn/true) — обновить их ожидания под новый дизайн (это согласованное изменение, не регрессия).

- [ ] **Step 4: Проверка состояния дисков (вместо коммита)**

`src/NetCat.Core/Models.cs` содержит 5 новых инициализаторов; тесты зелёные.

### Task 3: Интеграционная сборка (после отчёта Tor-агента)

**Files:**
- Read: `scripts/Build-Test.ps1`
- Create (артефакт): `artifacts/NetCat-DefaultState1/NetCat.exe` + `modules/` + manifest

**Interfaces:**
- Consumes: код из Task 2 + изменения Tor-агента (если есть).
- Produces: путь к артефакту для Task 4.

- [ ] **Step 1: Дождаться отчёта Tor-агента и влить его изменения в дерево**

Проверить результат сессии ses_d6f40765dffek7jMZxytTpCrBB; убедиться, что нет конфликтов с Models.cs.

- [ ] **Step 2: Проверить prerequisites сборки**

Убедиться, что существуют: `bin/modules.lock.json`, `bin/tg-runtime/NetCat.Telegram.exe`, geoip/geosite .dat, `bin/tor` (скрипты подтягивания есть в scripts/).

- [ ] **Step 3: Собрать**

Run: `powershell -File scripts/Build-Test.ps1 -BuildName NetCat-DefaultState1`
Expected: полный `dotnet test` (фильтр Category!=ExternalTorAcceptance&Category!=LocalSignedTorAcceptance) зелёный; артефакт `artifacts/NetCat-DefaultState1/NetCat.exe` создан, хеш записан в лог.

### Task 4: Деплой в VM11 + сброс состояния + проверка

**Files:**
- Modify (VM): scheduled task `NetCatYadro` (ре-таргет на новый exe)
- VM: `C:\NetCat-Test\DefaultState1\` (новая директория), `C:\Users\astra\AppData\Local\NetCat\*` (бэкап+сброс)

**Interfaces:**
- Consumes: артефакт Task 3.
- Produces: работающее в VM приложение с новыми дефолтами (для приёмки пользователем).

- [ ] **Step 1: Остановить приложение и его детей в VM**

Invoke-Command в VM11 (как astra): `Get-Process NetCat,sing-box,xray,tor | Stop-Process -Force`; подождать ~6 c; проверить, что TUN-адаптер ушёл и процессы мертвы.

- [ ] **Step 2: Бэкап, затем удаление сохранённого состояния (ПОРЯДОК ВАЖЕН)**

В `C:\Users\astra\AppData\Local\NetCat\`: скопировать `settings.dpapi`, `desired-state.json`, `desired-state.json.bak`, `ui-state.json` (если существуют) в те же имена + суффикс `.pre-defaults`. Затем УДАЛИТЬ оригиналы `settings.dpapi`, `desired-state.json` (+`.bak`), `ui-state.json`. Бэкап делать ДО удаления (процесс уже остановлен — файлы не пересоздадутся).

- [ ] **Step 3: Деплой нового артефакта в VM**

По образцу `.review/fix-baseline/files/scripts/verification/Deploy-Candidate26.ps1`: `New-PSSession -VMName VM11 -Credential $cred` + `Copy-Item -ToSession` артефакта `NetCat-DefaultState1` (exe + modules) в `C:\NetCat-Test\DefaultState1\`; сверить SHA256 гостя с хостом.

- [ ] **Step 4: Перевесить scheduled task и запустить**

В VM: обновить action задачи `NetCatYadro` на `C:\NetCat-Test\DefaultState1\NetCat.exe` (RunLevel Highest, LogonType Interactive, user astra); `Start-ScheduledTask NetCatYadro`; подождать ~20 c; проверить `Get-Process NetCat`.

- [ ] **Step 5: Автоматические проверки здоровья**

В VM: `diagnostic.log -Tail` содержит `desired vpn=off tun=on` и НЕТ строк автоподключения/ошибок Tor/sing-box на старте; TCP-тесты интернета: microsoft.com:443=OK, 1.1.1.1:443=OK (google:443=FAIL — регионалка, ожидаемо); процессы sing-box/xray/tor ОТСУТСТВуют (ничего не автозапущено).

- [ ] **Step 6: Ручная приёмка пользователем**

Сообщить пользователю: в VMNetCat запущен с новыми дефолтами — проверить визуально: «Общий режим: Весь трафик», VPN/TUN-переключатели и поведение (трей/восстановление/автозапуск) выкл, YouTube/Discord = «Через Zapret», zapret-компонент остановлен («висит в воздухе» до включения). Скриншот по запросу.