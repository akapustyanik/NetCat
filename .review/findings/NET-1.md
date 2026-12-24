<!-- пакет NET-1 · rev-network · 2026-12-11 · completed (перезапуск) · дословно из отчёта субагента -->

# Отчёт rev-network, пакет NET-1 (подписки и профили)

Прочитаны полностью все 8 файлов пакета: `SubscriptionClient.cs` (257 стр.), `SubscriptionScheduler.cs` (89), `Repositories.cs` (72), `SubscriptionDocument.cs` (155), `SubscriptionMerge.cs` (226), `ProfileImporter.cs` (364), `ProfileIdentity.cs` (47), `ProfileSettingsMerge.cs` (34). Контекст потребителей: `MainViewModel.cs` (фрагменты 815–844, 880–939, 1440–1619), `MainWindow.xaml.cs` (40–139, 200–309), `Models.cs` (1–139, 215–235), `SettingsValidation.cs`, `ProfileSecurity.cs`, `ProfileDisplayNames.cs`, тесты `Candidate32UnifiedSubscriptionTests`, `SubscriptionAcceptanceTests` (90–219), `SubscriptionAliasRegressionTests`. P0/P1 не найдено — типовые пути (base64-список ссылок, YAML-манифест, backoff, пиннинг DNS) выдерживают; находки ниже — P2 и P3.

## Находки

**NET-1a | P2 | src\NetCat.Network\SubscriptionScheduler.cs:67-72**
```
                catch (Exception)
                {
                    int failures = priorFailures + 1;
                    failureCounts[sub.Id] = failures;
                    int nextMinutes = BackoffMinutes(failures);
                    failed(sub.Id, $"Не удалось обновить подписку; прежние профили сохранены (повтор через {nextMinutes} мин).");
                }
```
Условие: фоновое обновление (плановый тик) падает не на `SubscriptionReadException`, а на любом другом исключении: `SubscriptionSecurityApprovalRequiredException` (`SubscriptionMerge.cs:3` — «требуется явное подтверждение в настройках подписки»), `InvalidDataException("Корректных профилей нет; прежняя подписка сохранена.")` (`SubscriptionMerge.cs:161` — например, сервер вернул HTML вместо конфига, детали `document.Errors` теряются, `SubscriptionMerge.cs:214` недостижима), либо конфликт ревизии (NET-1b). Интерактивный путь причину сохраняет (`MainWindow.xaml.cs:243` — `d.Error.Text = ... ex.Message`, диалог утверждения `:284-288`), фоновый — нет.
Что сломается: подписка с сервером, добавившим `insecure=true` (или отдавшим битый документ), молча перестаёт обновляться навсегда; в журнале — одинаковая неинформативная строка, backoff растёт до 240 мин; пользователь не знает, что нужно открыть окно «Подписки» и подтвердить.
Как опровергнуть: тест — scheduler c refresh, бросающим `SubscriptionSecurityApprovalRequiredException`; проверить, что в `failed(...)` попадает её текст (сейчас не попадёт).

**NET-1b | P2 | src\NetCat.UI\MainViewModel.cs:1526 + SubscriptionScheduler.cs:67-72**
```
            var revision = approvedRevision ?? ConfigRepository.Snapshot.Revision;
```
Условие: ревизия берется до 25-секундной загрузки (`MainViewModel.cs:1528`), а проверка — `MainViewModel.cs:1483-1484`:
```
            if (expectedRevision.HasValue && SettingsRevision != expectedRevision || canCommit?.Invoke() == false)
                throw new OperationCanceledException("Настройки изменены во время операции.");
```
За окно загрузки настройки меняют фон: learned-маршруты OpenVPN (`Repositories.cs:62-66` — `UpdateOpenVpnLearnedRoutesAsync` через `MainViewModel.cs:844`), failover-автопереключение (`MainViewModel.cs:1541`), правка пользователя.
Что сломается: сеть была исправна, документ скачан, но слияние отклоняется; в планировщике OCE не под cancel (`SubscriptionScheduler.cs:56` — `when (ct.IsCancellationRequested)` ложно) → считается сетевым сбоем, `failureCounts` растёт, backoff ускоряется до 240 мин из-за конфликтов, не связанных с сетью; причина «Настройки изменены во время операции» теряется (NET-1a).
Как опровергнуть: тест — refresh бросает OCE при смене ревизии; убедиться, что `GetFailureCount` вырос и сообщение в `failed` — обобщённое.

**NET-1c | P2 | src\NetCat.Engine\ProfileIdentity.cs:34-45 + SubscriptionMerge.cs:178**
```
        return string.Join('|',profile.Host.ToLowerInvariant(),profile.Port,profile.Protocol,transport,path,security,sni,CredentialHash(config));
```
и
```
            if (!seen.Add(stable)) { rejected++; continue; }
```
Условие: `CredentialHash` собирает только ключи `uuid/id/password/username/private_key/key` (`ProfileIdentity.cs:27`); в Key не входят `flow`, `public-key`/`short-id` reality, `alter_id`, `max-early-data`, ws-headers. Провайдер отдаёт по ссылке-подписке два входа на один сервер, отличающиеся только flow (xtls-rprx-vision vs none) или short-id. Для манифеста стабильность даёт `manifest:<id>` (`SubscriptionDocument.cs:44`), коллизии нет; для текстовых ссылок `stable = key` (`SubscriptionMerge.cs:177`).
Что сломается: оба профиля импортируются (`ImportProfilesAsync` — `MainViewModel.cs:1594` AddRange без дедупликации), но на первом плановом обновлении второй incoming отклоняется (`rejected++`), а его сохранённая копия удаляется как дубликат (`SubscriptionMerge.cs:199-200`) — вариант сервера теряется; в сводке видна только «отклонено: 1» без причины. `NormalizeSources` их не объединяет: `EquivalentConnection` сравнивает полный OutboundJson (`SubscriptionMerge.cs:88-92`).
Как опровергнуть: `ProfileIdentity.Key` для двух ссылок, отличающихся `&flow=xtls-rprx-vision`, — сейчас равны; тест Apply с двумя одинаковыми по key профилями в документе.

**NET-1d | P3 | src\NetCat.Network\SubscriptionClient.cs:94, 121-124**
```
        ct = deadline.Token;
```
```
            catch (OperationCanceledException) when (!ct.IsCancellationRequested || deadline.IsCancellationRequested)
            {
                throw new SubscriptionReadException(SubscriptionErrorKind.Timeout, "Превышено время ожидания ответа от сервера подписки (25 сек).");
            }
```
Условие: после строки 94 `ct` — токен deadline, поэтому filter всегда истиннен при OCE от `GetAsync`: отмена вызывающим токеном (linked-CTS отменяется вместе с deadline) превращается в `SubscriptionReadException(Timeout)`, а не в OCE. Внешний catch `:61` (`when (!ct.IsCancellationRequested)` с исходным токеном) этот путь уже не видит.
Что сломается: остановка приложения/закрытие окна во время загрузки (`MainWindow.xaml.cs:56` — `lifetime.Token`; планировщик — `maintenanceLifetime.Token`) даёт ложное «Превышено время ожидания… (25 сек)» и, через `SubscriptionScheduler.cs:60-65`, ложную запись сбоя и «повтор через N мин» на shutdown.
Как опровергнуть: тест с `CreateHandler`, ждущим отмены: отменить внешний токен — ожидается OCE на выходе `ReadAsync`, сейчас выйдет SRE(Timeout).

**NET-1e | P3 | src\NetCat.Network\SubscriptionClient.cs:73-76**
```
        catch (SocketException)
        {
            throw new SubscriptionReadException(SubscriptionErrorKind.Dns, "DNS: не удалось разрешить имя сервера подписки.");
        }
```
Условие: «чистый» SocketException до этого catch может прийти только из чтения тела (`SubscriptionClient.cs:166` — обрыв соединения при transfer; DNS уже закрыт строками 105-108, connect — `PinnedHandler`). Если SocketsHttpHandler не оборачивает его в IOException/HttpRequestException, обрыв посередине 8-МБ загрузки会得到 сообщение про DNS.
Что сломается: пользователь видит «DNS: не удалось разрешить имя» при исправном DNS и упавшем соединении во время скачивания.
Как опровергнуть: handler с `ReadAsStreamAsync`, бросающим SocketException при чтении, — проверить Kind; либо убедиться, что handler всегда заворачивает в IOException (тогда путь мёртв).

**NET-1f | P3 | src\NetCat.Network\SubscriptionClient.cs:173**
```
                var result = Encoding.UTF8.GetString(body.ToArray());
```
Условие: `Content-Type.charset` ответа нигде не читается (в файле нет `Charset`); сервер отдаёт windows-1251/GBK (типично для старых панелей) либо UTF-16.
Что сломается: кириллические имена профилей — кракозябры (разбор продолжится, identity не зависит от имени); additionally BOM (`\uFEFF`) остаётся в строке: проверка пустоты `:174` его не видит (он не whitespace), а `ProfileImporter.cs:29` его снимает — ответ «только BOM» пройдёт как непустой.
Как опровергнуть: ответ в windows-1251 с полем `name: Тест` — имена в профилях побиты.

**NET-1g | P3 | src\NetCat.Engine\SubscriptionMerge.cs:156-157**
```
    public static AppSettings Prepare(AppSettings current, Guid subscriptionId, IEnumerable<Profile> profiles, bool approveSecurityChanges = false, bool restoreExclusions = false) =>
        Apply(current, subscriptionId, new ImportResult(profiles.ToList(), []), approveSecurityChanges, restoreExclusions).Settings;
```
Условие: диалог импорта передаёт только `result.Profiles` (`MainWindow.xaml.cs:118-122` → `MainViewModel.cs:1589-1596` → `Import` → `Prepare`), `CompleteSnapshot`/`ReceivedCount` исходного документа отбрасываются.
Что сломается: повторный импорт полного манифеста (провайдер урезал список) не удаляет отсутствующие профили — deletion-полномочие есть только у планового обновления; сводка импорта врёт про «Получено» (`ReceivedCount=0` → fallback `Profiles.Count + Errors.Count`, `SubscriptionMerge.cs:214`).
Как опровергнуть: `Import` с манифестом `complete:true` и одним профилем поверх двух сохранённых — третий сохранится, два прежних останутся.

**NET-1h | P3 | src\NetCat.Engine\SubscriptionDocument.cs:106-107, 152**
```
        var allowed = new HashSet<string> { "name", "type", "server", "port", "uuid", "password", "cipher", "alterId", "udp", "tls", "servername", "sni", "skip-cert-verify", "client-fingerprint", "alpn", "flow", "network", "ws-opts", "grpc-opts", "reality-opts", "obfs", "obfs-password", "congestion-controller", "udp-relay-mode", "disable-sni", "reduce-rtt" };
        if (p.Any(k => !allowed.Contains(k.Key))) throw new NotSupportedException();
```
и
```
        if (type == "tuic") { o["congestion_control"] = S("congestion-controller", "bbr"); o["udp_relay_mode"] = S("udp-relay-mode", "native"); o["zero_rtt_handshake"] = B("reduce-rtt"); }
```
Условие: Clash-YAML с `udp: false` (или `congestion-controller`/`reduce-rtt` у не-tuic типа). Ключ «udp» в allowed, но `B("udp")` ни разу не вызывается; tuic-ключи читаются только в ветке `type == "tuic"`.
Что сломается: тихая потеря параметра вопреки комментарии «Fail closed on extensions we cannot represent; never silently lose obfs» (`:105`) — obfs берегут, `udp: false` — нет; профиль получит дефолтный UDP.
Как опровергнуть: YAML-прокси с `udp: false` — в OutboundJson нет ни одного udp-поля.

**NET-1i | P3 | src\NetCat.Network\SubscriptionScheduler.cs:12-13, 17, 34**
```
    private readonly Dictionary<Guid, DateTimeOffset> attempts = [];
    private readonly Dictionary<Guid, int> failureCounts = [];
```
```
    public int GetFailureCount(Guid id) => failureCounts.GetValueOrDefault(id, 0);
```
```
            foreach (var sub in read())
```
Условие: (а) подписка удалена — записи `attempts`/`failureCounts` не чистятся никогда (рост словарей за сессию); (б) ручное обновление через `MainWindow.xaml.cs:243` проходит мимо планировщика — успех не сбрасывает серию неудач (`failureCounts.Remove` только в `SubscriptionScheduler.cs:54`), после ручного успеха авто-повтор всё ещё ждёт раздутый backoff; (в) `read()` — снимок списка на тик: если первый sub в цикле схлопнул алиасы (`SubscriptionMerge.cs:59`), для второго `Single(s => s.Id == id)` (`MainViewModel.cs:1527`) бросит InvalidOperationException → сбой для уже несуществующей подписки.
Что сломается: мусорные записи и ложные сбои в journals при легаси-настройках с алиасами; `GetFailureCount` потребляется только тестами (`SubscriptionAcceptanceTests.cs:237`).
Как опровергнуть: тест — удалить sub из настроек между тиками (записи останутся); тест — ручной успех без сброса `GetFailureCount`.

**NET-1j | P3 | src\NetCat.Engine\ProfileImporter.cs:86**
```
            catch (Exception e) when (e is not OutOfMemoryException) { result.Errors.Add($"Строка {i + 1}: " + (e is NotSupportedException ? e.Message : "Некорректные параметры ссылки: " + e.GetType().Name)); }
```
Условие: битая ссылка, бросающая не NotSupportedException: NullReferenceException (`v["add"]!` при отсутствии поля, `ProfileImporter.cs:110`), UriFormatException, IndexOutOfRange (`ss[1]` при `:165`).
Что сломается: в предпросмотре импорта (`MainWindow.xaml.cs:130`) пользователь видит «Строка 3: Некорректные параметры ссылки: NullReferenceException» — имя типа исключения вместо сути.
Как опровергнуть: parse ссылки `vmess://` без `add` — текст ошибки содержит «NullReferenceException».

**NET-1k | P3 | src\NetCat.Core\ProfileSettingsMerge.cs:17**
```
            if(live==null)throw new OperationCanceledException("Профиль уже удалён другой операцией.");
```
Условие: пользователь удалил профиль в UI (его нет в `edited`), и параллельная операция (полный манифест) уже удалила его из хранилища (`live==null`). Строка 16 (`DeepEquals(b,a)`) не спасает: `a==null`, `b` — профиль, не равны.
Что сломается: весь черновик отклоняется целиком (все прочие правки пользователя теряются), хотя намерение (профиль удалён) уже удовлетворено; повторный commit проходит (baseline обновится projection'ом).
Как опровергнуть: тест `Merge([X], [], [])` — бросит «Профиль уже удалён другой операцией», хотя результат совпал бы с intent.

**NET-1l | P3 | src\NetCat.Network\Repositories.cs:28, 43-55**
```
    public AppSettings CurrentSettings => Snapshot.Read();
```
```
        finally { gate.Release(); }
        foreach (var handler in ConfigurationChanged?.GetInvocationList() ?? [])
        {
            try { ((Action<ConfigurationSnapshot>)handler)(published); }
            catch (Exception ex) { try { ProjectionFailed?.Invoke(ex); } catch { } }
        }
```
Условие: каждый тик планировщика и каждый UI-путь дёргают `CurrentSettings` — полная десериализация AppSettings на каждое обращение; `UpdateSettingsAsync` сериализует заново; события публикуются после release gate, поэтому два конкурентных обновления могут доставить снапшоты в обратном порядке (старая ревизия после новой).
Что сломается: ничего фатального — потребитель защищён ревизией (`MainViewModel.cs:827` `if (snapshot.Revision <= projectedRevision) return;`), но порядок событий не гарантирован, а десериализация на каждый доступ — скрытая цена; `MainViewModel.cs:829-830` вообще вызывает `snapshot.Read()` дважды.
Как опровергнуть: контить вызовы `CurrentSettings` за тик; или тест с двумя конкурентными `UpdateSettingsAsync` — зафиксировать инверсию порядка в обработчике.

**NET-1m | P3 | src\NetCat.Engine\SubscriptionMerge.cs:214**
```
        sub.LastRefreshSummary = outcome.Summary(document.ReceivedCount > 0 ? document.ReceivedCount : document.Profiles.Count + document.Errors.Count);
```
Условие: свойство `Subscription.LastRefreshSummary` (`Models.cs:104`) пишется при каждом слиянии и сохраняется в settings.dpapi, но читателей нет ни в src, ни в тестах (grep: только определение и запись).
Что сломается: мёртвое хранилище — «Получено/добавлено/удалено…» видно только в момент интерактивного обновления и в журнале; в окне подписок история последнего результата не показывается (окно `MainWindow.xaml.cs:200-263` читает только `CountExcluded`).
Как опровергнуть: grep-потребителей `LastRefreshSummary` — два (Models.cs:104, SubscriptionMerge.cs:214).

**NET-1n | P3 | src\NetCat.Engine\ProfileImporter.cs:33, 274-275, 278, 352**
```
        if (Regex.IsMatch(input, @"(?m)^\s*(client|dev\s+(tun|tap))\s*$"))
```
```
            if (key is "route" or "route-ipv6" or "route-gateway" or "route-metric")
                throw new InvalidDataException("Статические маршруты .ovpn пока не поддерживаются: " + key + ". Удалите эту директиву; NetCat устанавливает только проверенные IPv4-маршруты PUSH. IPv6 и перехват default route не поддерживаются.");
```
```
            if (!inline && Regex.IsMatch(t, @"^(--)?(redirect-gateway|redirect-private|route|route-ipv6|route-gateway|dhcp-option|register-dns|block-outside-dns|windows-driver|dev-node|script-security|auth-user-pass|management|route-nopull|route-noexec|ncp-ciphers)\b")) continue;
```
Условие: расхождение Validate↔Prepare. (а) `Prepare` (стр. 352) снимает `route*` и `management`, но `Validate` (`:274` и отсутствие `management` в Allowed `:245-252`) отклоняет их раньше — стрипы мертвы для достижимых конфигов. (б) Обнаружение ovpn принимает `dev tap` (`:33`), а Validate требует `dev tun` (`:278`) — сообщение винит директиву `dev`, а не `tap`.
Что сломается: ничего функционально; misleading-сообщения и мёртвый код валидации/нормализации.
Как опровергнуть: `.ovpn` с `dev tap` — ошибка «Не поддерживается директива OpenVPN: dev»; `.ovpn` с `management` — ошибка от Validate, стрип в Prepare недостижим.

**NET-1o | P3 | src\NetCat.Engine\SubscriptionMerge.cs:3, 184**
```
public sealed class SubscriptionSecurityApprovalRequiredException(int count) : IOException($"Подписка отключает проверку TLS-сертификатов в {count} профилях. Обновление не применено; требуется явное подтверждение в настройках подписки.");
```
```
                throw new SubscriptionSecurityApprovalRequiredException(1);
```
Условие: exception всегда конструируется с `1` (бросается на первом профиль-кандидате), текст — «в 1 профилях» (несогласованное склонение), хотя профилей с отключённым TLS может быть много (их все показывает интерактивный диалог, `MainWindow.xaml.cs:286`).
Что сломается: неточная/несогласованная фраза в сообщении и в `d.Error.Text`; count-параметр — мёртвая гибкость.
Как опровергнуть: документ с двумя `insecure=true` — текст исключения по-прежнему «в 1 профилях».

**NET-1p | P3 | src\NetCat.Network\SubscriptionClient.cs:8-24**
```
public enum SubscriptionErrorKind
{
    None,
    InvalidUri,
    InsecureBlocked,
    PrivateNetworkBlocked,
    Dns,
```
(и `:21-23`: `InvalidDocument,` / `RedirectLoop,` / `Storage`)
Условие: 7 из 14 членов (None, InvalidUri, InsecureBlocked, PrivateNetworkBlocked, InvalidDocument, RedirectLoop, Storage) ни разу не выбрасываются в src; в src их не иThrow-ятся — только Dns/Tcp/Tls/Http/Timeout/ContentTooLarge/EmptyDocument; `Kind` читают только тесты.
Что сломается: мёртвая дискриминирующая поверхность — UI не может ветвиться по причинам, которые enum обещает (RedirectLoop, Storage, PrivateNetworkBlocked фактически живут в InvalidDataException без Kind).
Как опровергнуть: grep `SubscriptionErrorKind\.` по src — 7 членов отсутствуют среди аргументов конструктора.

## Проверено и не является багом (калибровка)

- Пиннинг DNS в `PinnedHandler` (`SubscriptionClient.cs:214-256`): connect к валидированным адресам, повторный DNS не делается, redirect'ы ревалидируются на каждой итерации (`:97-141`), redirect на private/http блокируется — TOCTOU закрыт.
- 25-сек дедлайн покрывает всю цепочку редиректов и чтение тела (`:92-94, 166`); лимит 8 МБ и по ContentLength, и по потоку (`:159-169`).
- YAML-хардненинг: без aliases/tags/мультидокументов, глубина 64, 65536 событий (`SubscriptionDocument.cs:58-66`); fail-closed на неизвестных ключах (`:107`).
- Манифест: уникальность id, XOR uri/outbound, версия/структура, `complete:true` + `rejected==0` как единственное полномочие на удаление (`SubscriptionDocument.cs:29-50`, `SubscriptionMerge.cs:205`) — покрыто тестами.
- Семантика алиасов `Min(UpdateHours)`/`All(AllowInsecureTransport)` (`SubscriptionMerge.cs:51-52`) и `UpdateHours=0` = только вручную (`SubscriptionScheduler.cs:37`) — протестированы как намеренные (`SubscriptionAliasRegressionTests.cs:45,54,104-107`; `Candidate32UnifiedSubscriptionTests.cs:121-126`).
- Блокировка, если **любой** адрес privado (`SubscriptionClient.cs:109`), — объявлена консервативной политикой (`:195-197`).
- Backoff 15/30/60/120/240 и сброс серии при успехе (`SubscriptionScheduler.cs:19-26, 54`) — протестированы (`SubscriptionAcceptanceTests.cs:197-206`).
- Утверждение безопасности при TLS-даунгрейде и его интерактивный диалог (`SubscriptionMerge.cs:183-184`, `MainWindow.xaml.cs:284-288`) — намеренные.
- `ProfileSettingsMerge.Merge` — полевой three-way merge корректно обрабатывает новые поля и неудалённые конфликты (`ProfileSettingsMerge.cs:21-27`); конфликт = OCE без токена (см. NET-1k).

## Не прочитано

- **Потребители вне пакета — только фрагменты**: `MainViewModel.cs` (~2036 строк; прочитано 815-844, 880-939, 1440-1619), `MainWindow.xaml.cs` (40-139, 200-309), `Models.cs` (139-215 — середина AppSettings не читалась), `SettingsValidation.cs` (1-45), `OpenVpnBundle.cs` (только grep), `SingBoxConfig.cs` (только grep — конфиг sing-box из профилей, чужая тема).
- **Тесты**: не читались `Candidate31SubscriptionTests.cs`, `DeletedSubscriptionProfileTests.cs`, остальная часть `SubscriptionAcceptanceTests.cs` (1-89, 219+), остальные 200 тест-файлов (ERR-пакет).
- **По правилам не читались**: `configs.txt` (ссылки подписок), `gateway.json`, `*.ovpn`, `artifacts/`, `docs/`.
- Не проверялся рантайм (приложение не запускалось): поведение SocketsHttpHandler при обрыве тела (NET-1e), факический порядок событий ConfigurationChanged под нагрузкой (NET-1l) — только по коду.