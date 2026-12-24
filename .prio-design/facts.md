# Факты: как УЖЕ работает маршрутизация в NetCat (разведка для фичи «приоритизация трафика»)

Дата: 2026-12-16. Ревизия: a734681. Все цитаты дословны, file:line — абсолютные пути от D:\MyNetCat_v1.0.

## 1. Доменная/процессная маршрутизация

**Типы правил (доменная модель)** — `src\NetCat.Core\Models.cs:6-9`:
```csharp
public enum RuleKind { Domain, ExactDomain, Process, ExecutablePath, IpCidr, GeoSite, GeoIp }
public enum RouteTarget { Direct, Vpn, OpenVpn, Block }
public enum ServiceRoute { Vpn, Zapret }
public enum RoutingMode { Rules, Global, SelectiveVpn, SelectiveDirect }
```
Правило = плоская запись без приоритета/веса (`Models.cs:86-95`): `Id, Enabled, Kind, Value, Target, Network(""|tcp|udp), Port`. Порядок в списке = приоритет («Первое совпадение побеждает» — caption в `src\NetCat.UI\MainWindow.xaml:57`).

**Генерация sing-box config** — `src\NetCat.Engine\SingBoxConfig.cs:17` `public static JsonObject Build(AppSettings s, ...)`. Маппинг RuleKind→ключ sing-box (`SingBoxConfig.cs:300`):
```csharp
var key = r.Kind switch { RuleKind.Domain => "domain_suffix", RuleKind.ExactDomain => "domain", RuleKind.Process => "process_name", RuleKind.ExecutablePath => "process_path", _ => "ip_cidr" };
```
Плюс фильтры `network`/`port` на не-DNS правила (`:302`). GeoSite/GeoIp компилируются в geoip/rule-set матчи через GeodataCache (`:143-159`).

**Процессная маршрутизация ЕСТЬ** (process_name/process_path):
- пользовательские правила Kind=Process/ExecutablePath (цикл по `s.Rules.Where(r => r.Enabled)` — `:160-179`);
- встроенные process-обходы: `:129` `["process_name"] = Array(["NetCat.exe", "sing-box.exe", "xray.exe", "openvpn.exe"])` → direct; `:185` `NetCat.Telegram.exe, TgWsProxy_windows.exe` → direct; `:199-201` Discord.exe+Canary/PTB/Development → discordTarget (отдельное udp-правило на голосовые порты `19294:19344, 50000:50100`); `:203` Telegram.exe → telegram; `:125-127` tor/front-proxy process_path → direct.
- `["find_process"] = true` (`:261`) — Windows-атрибуция процессов включена.

**Протоколы**: как тип правила в UI нет; в сгенерированном конфиге есть только `["protocol"] = "dns"` для hijack-dns (`:102`) и `network: tcp/udp` + port/port_range как фильтры. Protocol-rule (quic/tls и т.п.) не поддерживается.

**«Классы»/группы трафика**: явной абстракции класса/приоритета НЕТ. Есть неявные группировки:
- `ServiceDomains.YouTube/Discord/Telegram/TelegramIps` — захардкоженные списки доменов/CIDR (`Models.cs:224-235`), применяются в `SingBoxConfig.cs:196-205`;
- сценарии `ServiceRoute {Vpn, Zapret}` для YouTube/Discord (`Models.cs:8`, `SingBoxConfig.cs:196-201`);
- списки `LocalDomains` / `OpenVpnDomains` (`Models.cs:171-174`, `SingBoxConfig.cs:191-192`);
- rule_set `openvpn-owned` / `openvpn-domains` (`SingBoxConfig.cs:264-267`);
- режимы RoutingMode меняют только fallback: `:226` `var fallback = main != null && s.Mode is RoutingMode.Global or RoutingMode.SelectiveDirect ? Target(RouteTarget.Vpn) : "direct";`

## 2. UI-раздел «маршрутизация»

- Вкладка `MainWindow.xaml:56` `<TabItem Header="Маршрутизация">` (строки 56-75): caption о семантике (`:57`), общий режим + физический адаптер (`:58`), встроенные правила сервисов + Scenario (`:59`), кнопки управления правилами `:60` (`＋ Правило`, `Добавить EXE`, `Из запущенных`, `Список доменов`, `Добавить стандартный пресет`, `Изменить/Удалить/↑/↓`), список `ListBox x:Name="RulesGrid" ItemsSource="{Binding Rules}"` (`:62-69`: колонки — индикатор Enabled, Value+Kind, бейдж Target, «Протокол/Порт»), кнопки `Применить правила` / `Проверить маршрут` / `Показать конфигурацию` (`:74`).
- Коллекция правил: `MainViewModel.cs:28` `public ObservableCollection<RoutingRule> Rules { get; } = [];`
- Редактор правила: `src\NetCat.UI\RuleEditor.cs:12` группы `{"Домен","Приложение","IP / подсеть","GeoSite · группа доменов","GeoIP · страна / сеть"}`, цель — `Enum.GetValues<RouteTarget>()` (`:16`); авто-конверсия Process→ExecutablePath по пути (`:32`).
- «Из запущенных»: `src\NetCat.UI\ProcessPickerWindow.xaml.cs:23` — выбор процесса + цель `Напрямую/Через VPN/Через OpenVPN/Блокировать`.
- Сценарии YouTube/Discord: ComboBox'ы на вкладке Zapret (`MainWindow.xaml:78`) → `YouTubeIndex`/`DiscordIndex` (`MainViewModel.cs:560-561`) → `State.YouTube/Discord` (ServiceRoute); строка сценария `MainViewModel.cs:766` `public string Scenario => $"YouTube → {RussianLabels.Of(State.YouTube)}; Discord → {RussianLabels.Of(State.Discord)}";`. В конфиге сценарии превращаются в domain_suffix-правила (`SingBoxConfig.cs:196-201`).
- Применение: `MainViewModel.cs:809` `Rules.CollectionChanged += ... ScheduleRoutesApply();` → debounce 150 мс (`:516-538`) → `ApplyRoutesAsync` (`:1457-1461`): `CommitDraftAsync` + `RuntimeCoordinator.ReconcileAsync(ReconcileReason.UserChangedSettings)`. Автоприменение add/edit/reorder/remove проверено смоуком `src\NetCat.UI\LiveRulesSmoke.cs:27-36` (включая порядок: «Rule order was not applied»).
- «Проверить маршрут» — клиентская симуляция матчинга по тем же правилам (`MainWindow.xaml.cs:350-359`); «Показать конфигурацию» — предпросмотр `SingBoxConfig.Build` (`:345-349`).
- Стандартный пресет: `src\NetCat.Core\RoutingPreset.cs:6-17` (category-ads-all→Block, category-ru/ru/xn--p1ai→Direct), «Append, never replace/reorder an existing user decision».

## 3. Шейпинг/лимиты

**Bandwidth-лимитов нет.** grep по `up_bound|down_bound|limiter|throttle|rate.?limit|token.?bucket|shaper|Bandwidth` по `src\` — ни одного механизма ограничения скорости; в генерируемом sing-box конфиге нет полей лимитера. Все совпадения «лимит» — строки логов/размеры проб.

Что ЕСТЬ вместо этого:
- **Бюджеты числа соединений** (не байт): `src\NetCat.Network\LocalSocksAdmission.cs:10-12` — `SemaphoreSlim pending = new(512); tcp = new(512); udp = new(1024);` («Pending authentication, TCP and UDP have separate, atomic budgets», `:3-7`). Используется в GuardedVpnGateway.cs:18, GuardedDirectGateway.cs:34, ManagedTorGateway.cs:17.
- **Счётчики трафика — только уровень физического интерфейса**: `src\NetCat.Network\TrafficMonitorService.cs:21-42` (`IPStatistics.BytesReceived/BytesSent`), расчёт Мбит/с `:256-268`, сэмпл 1 с (`:96-98`). UI-график 60 с — `src\NetCat.UI\MainWindow.xaml.cs:1080-1107`. Per-flow/per-class статистики нет.
- ProfileTrafficProbe — одноразовая health-проба фиксированных объёмов (`ProfileTrafficProbe.cs:21-22` DownloadBytes=128KB/UploadBytes=16KB), не статистика.
- NetworkResourcePressure — детект давления на сокеты (ENOBUFS/EACCES-класс, `NetworkResourcePressure.cs:8-19`), не bandwidth.

## 4. Транспортная топология

**Вход трафика**: TUN-адаптер + локальный SOCKS/mixed-inbound. `SingBoxConfig.cs:255`:
```csharp
if (tun) inbounds.Add(new JsonObject { ["type"] = "tun", ["tag"] = "tun", ["interface_name"] = "NetCat-TUN", ["address"] = Array(tunAddresses), ["auto_route"] = true, ["strict_route"] = false, ["stack"] = tunStack ?? "mixed", ["udp_mapping"] = "address_and_port_dependent", ["mtu"] = 1400 });
```
Локальный inbound — только loopback: `:228` `["type"] = "mixed", ["tag"] = "local", ["listen"] = "127.0.0.1", ["listen_port"] = port ?? s.SocksPort` (дефолт 10808, `Models.cs:163`); UI: `MainViewModel.cs:622` `LocalEndpoint => ... $"HTTP / SOCKS5 · 127.0.0.1:{...}"`. TUN требует прав администратора (`README.md:16`).

**Чужая машина через NetCat: механики НЕТ.** Upstream-туннелей (wireguard/gateway/ICS) в коде нет: `wintun.dll` — лишь провайдер TUN-стека sing-box (`src\NetCat.Updater\ModuleUpdater.cs:153` `["wintun"] = ("WireGuard/wintun", "", "wintun.dll")`); интерфейсы wireguard/tailscale исключаются из кандидатов «физического» адаптера (`src\NetCat.Network\PhysicalNetwork.cs:42`). SOCKS слушает только 127.0.0.1 → для внешней машины потребовалась бы новая привязка listener'а или раздача на стороне Windows. В доках сценарий «сервер юзера гонит трафик через NetCat» не описан.

**Карта ролей (Network-слой)**:
- `RouterService` (`RouterService.cs:10`) — владелец процессов sing-box/xray/tor/openvpn; строит router.json через `SingBoxConfig.Build` (`:564`), валидирует, атомарно подменяет и РЕСТАРТует ядро (`:566-583`); fingerprint fast-path: если конфиг не изменился — рестарта нет (`ComputeConfigFingerprint` `:306-313`, проверка `:324`).
- `GuardedVpnGateway` (`GuardedVpnGateway.cs:9-12`) — «Automatic VPN is a distinct authenticated channel from deliberate user VPN. It never resolves names: the ownership decision precedes handing the original SOCKS target to the native VPN transport.» Локальный аутентифицированный SOCKS-релей между sing-box и нативным VPN-диалом.
- `GuardedDirectGateway` (`GuardedDirectGateway.cs:10-12`) — «Fixed authenticated SOCKS endpoint in the main config. Every automatic direct send consults in-process ownership, independently of native rule-set reload.»
- `NetworkRecovery` (`NetworkRecovery.cs:9-23`, RouterHealth) — структурное здоровье TUN (интерфейс/маршруты/data-path/DNS) для решений рекавери.
- `RuntimeCoordinator` (`RuntimeCoordinator.cs:7, 225-245`) — сериализует все reconcile-проходы одним `reconcileGate`, ретраи/backoff.
- `TrafficMonitorService` — фоновый сэмпл скоростей для UI (см. §3).
- `TcpRelay` (`TcpRelay.cs:9-26`) — двусторонний pump 16 КБ буфером между сокетами, idle-timeout 2 мин; без учёта байтов/скорости.

## 5. Точки контроля для классификации flow / применения лимита-приоритета

1. **`SingBoxConfig.Build` (`src\NetCat.Engine\SingBoxConfig.cs:17-296`, пользовательский цикл правил `:160-179`)** — единственная точка, где рождается вся таблица route-правил и outbound'ы; приоритет = порядок правил + выбор outbound-тега. Новый класс трафика выражается здесь (правила/rule-set/отдельный outbound). Цена: любое изменение → полный рестарт sing-box (`RouterService.cs:577-583`: `await core.StopAsync(); ... File.Move(next, active, true); StartCore(active);`), а правила входят в fingerprint (`EffectiveRuntimeConfigBuilder.cs:37,57` RoutingRulesFingerprint). Hot-reload правил в sing-box не используется.
2. **In-process SOCKS-релеи Guarded-шлюзов (`GuardedVpnGateway.cs:27-40` Accept/Serve/Target, `GuardedDirectGateway.cs`, pump в `TcpRelay.cs:9-26`)** — .NET-код, который видит каждое соединение (SOCKS CONNECT: host/port уже парсятся в `GuardedVpnGateway.Target` `:33-40`) на «автоматических» каналах VPN/Direct; `LocalSocksAdmission` уже делает бюджетные допуски по классам (pending/tcp/udp) — естественное место для per-class лимитов соединений и байтового троттлинга (в `TcpRelay.CopyAsync` нет никакого контроля скорости). Ограничение:процесс-атрибуция здесь теряется (sing-box уже отдал соединение по tag'ам), классификация — по destination host/port.
3. **`TrafficMonitorService.Sample` (`TrafficMonitorService.cs:167-271`) + `ITrafficStatisticsProvider` (`:15-19`)** — готовый 1-секундный цикл сэмплирования и абстракция провайдера счётчиков; расширяем до per-class/per-outbound счётчиков для feedback-приоритизации. Сейчас считает только физический интерфейс.
   (Дополнительно: `RuntimeCoordinator.ReconcileAsync` `RuntimeCoordinator.cs:225-245` — event-driven вход для применения новых приоритетов в рантайме без рестарта UI-потока.)

## 6. Цитаты из доков

- `.review\HANDOFF-5000.md:16`: «NetCat (elevated, TUN) + sing-box (несколько дочерних) + WinDivert/winws (zapret).»
- `.review\HANDOFF-5000.md:73`: «`src\NetCat.Engine\SingBoxConfig.cs` — генерация router.json (маршруты :196 youtube, inbound'ы, outbound'ы; :52-64/164/232/241 vpn-wiring).»
- `.review\FIX-LOG.md:251`: «router.json: правило youtube.com → **outbound=vpn** (было direct).» (инцидент YouTube: `SingBoxConfig.cs:196` `YouTube==Zapret ⇒ outbound=direct` резал TLS у youtube.com — FIX-LOG:242)
- `.review\FIX-LOG.md:282`: «Steam/CS2/uTorrent/Telegram → direct-правила (process_name/process_path).»
- `.review\FIX-LOG.md:563`: «Опция stack (SingBoxConfig). Хвостовой опц. параметр `string? tunStack = null` в Build (:17); :255 → `tunStack ?? "mixed"` — **дефолт НЕ изменён**… TunStackOverride входит в ComputeConfigFingerprint… переключение стека вызывает РЕСТАРТ, а не пропускается fast-path'ом».
- `.review\REPORT.md:71`: «ProcessHost.ObserverError … НЕ подключён ни в одном из 6 продакшн-хостов (RouterService.cs:90, …) … 15-секундные остановки sing-box/tor/zapret в diagnostic.log — без единой строки-причины.» (дыра наблюдаемости рантайма маршрутизации)
- `README.md:9`: «TUN и правила для приложений, доменов и IP-адресов.»

## Итог для проектирования

- Маршрутизация сейчас = плоский упорядоченный список правил (первое совпадение побеждает) + жёстко зашитые сервисные домены/процессы; приоритетов/весов/классов нет.
- Процессная маршрутизация уже работает (process_name/process_path, find_process=true) — база для «классов по приложениям» есть.
- Шейпинга нет вообще; есть только бюджеты соединений (LocalSocksAdmission) и агрегатная скорость физ-интерфейса (TrafficMonitorService).
- Любое изменение правил = полный рестарт sing-box (fingerprint), in-process релеи Guarded-шлюзов — единственное место с per-connection контролем в managed-коде.
- Чужие машины сейчас не могут ходить через NetCat (loopback-only SOCKS, TUN только на своей машине); фича «приоритизация» для внешнего трафик-хоста потребует отдельного решения о входе.