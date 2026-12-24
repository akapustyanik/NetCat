# Yandex Cloud CDN + XHTTP: реализуемость

**Вывод на 2026-11-04: HOLD / NO-GO для включения в MVP и любых реальных облачных/DNS/серверных изменений.** Протокол на бумаге можно исследовать, но доступная документация выявляет существенное несоответствие HTTP semantics. Требуются письменное подтверждение поддержки Yandex и контрольный end-to-end эксперимент отдельного этапа после согласований. Создание ресурса/платёж не выполнялись.

## Предполагаемый поток

```mermaid
sequenceDiagram
  participant A as Android Xray client
  participant C as Yandex CDN edge (TLS termination)
  participant O as HTTPS origin/reverse proxy
  participant X as Xray on HSHP
  A->>C: HTTPS XHTTP uplink request(s)
  C->>O: HTTP or separate HTTPS origin request
  O->>X: reverse proxy to Xray service
  X-->>O: download data/response stream
  O-->>C: origin response
  C-->>A: CDN response
```

HTTPS client→CDN и CDN→origin — две раздельные TLS сессии. HTTPS между edge и origin не устраняет видимость TLS plaintext на CDN edge. VLESS Encryption потенциально добавляет client-to-Xray payload confidentiality; exact совместимость (VLESS flow, pinned Xray releases, XHTTP mode, config) **не подтверждена экспериментом**. CDN всё равно видит имена, HTTP headers, время/объём и может отклонить запрос.

## Проверенные ограничения источников

1. В Yandex CDN POST/PUT/PATCH/DELETE отключены по умолчанию и требуют обращения в техническую поддержку. GET/HEAD/OPTIONS не должны нести body; при body CDN отвечает 413. Источники: [clients to servers](https://yandex.cloud/ru/docs/cdn/concepts/clients-to-servers), [troubleshooting](https://yandex.cloud/ru/docs/cdn/troubleshooting), состояние страниц проверено 2026-11-04.
2. CDN→origin поддерживает HTTP или HTTPS; для HTTPS требуется собственный домен/валидный сертификат; Host/SNI настраиваются; источник должен ответить в пределах документированного 5-секундного лимита ряда upstream запросов; backend только IPv4. Источник: [servers to origins](https://yandex.cloud/ru/docs/cdn/concepts/servers-to-origins), обновление 2026-06-22.
3. WebSocket требует согласования с поддержкой; документация не гарантирует произвольный долгий двунаправленный streaming или бесконечные response body. CDN может кешировать; transport path должен исключить кэш. См. [troubleshooting](https://yandex.cloud/ru/docs/cdn/troubleshooting), [caching](https://yandex.cloud/ru/docs/cdn/concepts/caching).
4. Собственный hostname настраивается CNAME к назначенному `*.topology.gslb.yccdn.ru`; hostname после создания нельзя менять. Перед созданием нужно выбрать домен и проверить DNS control. См. [quickstart](https://yandex.cloud/ru/docs/cdn/quickstart/server).
5. Прайсинг (обновлён 2026-09-10) использует помесячную модель и включённые лимиты для ресурсов, сверхлимит зависит от региона/валюты; реальный тариф и backend инфраструктуру надо пересчитать до создания: [pricing](https://yandex.cloud/ru/docs/cdn/pricing). Никакие тарифы или фактический расход не рассчитывались.

## XHTTP несовпадение и гипотезы

Xray transport config подтверждает `packet-up`, `stream-up`, `stream-one` и поля `uplinkHTTPMethod`, `uplinkDataPlacement`. В `packet-up` uplink разбит на отдельные HTTP запросы; Xray допускает GET в соответствующем режиме и размещение данных в headers/cookie. Источники: [Xray transport method source](https://github.com/XTLS/Xray-core/blob/main/infra/conf/transport_method.go), [XHTTP discussion](https://github.com/XTLS/Xray-core/discussions/4113). Это **не** доказательство поведения CDN.

- Если использовать обычный XHTTP POST uplink, он требует явного разрешения Yandex.
- Если использовать `packet-up` GET + headers, требования Yandex «GET без body» формально могут совпасть, но неизвестно, сохраняются ли крупные/частые headers; лимит размера header, допустимость нестандартных headers, cache key, rate limits, normalization, buffering, timeouts и устойчивость long polling не подтверждены.
- `stream-up`/`stream-one` нуждаются в длительном POST/response stream, что конфликтует с недоказанной buffering/timeout моделью CDN. Успешный TLS/HTTP 200 или короткий тест не подтверждает полноценный VPN dataplane.
- CDN может менять/удалять headers или переиспользовать cache response. Нужны no-cache правила и уникальные session identifiers, но они не устраняют ограничения метода и долгого потока.

Технические параметры XHTTP сверять на строго зафиксированном Xray commit/tag; `main` меняется. Не задавать произвольный payload size в headers: измерить реальный packetization, протоколные поля и лимиты поддержки.

## Зависимые компоненты (только будущий план)

1. Собственный контролируемый домен с возможностью внести CNAME; согласованный CDN hostname.
2. Yandex CDN resource, origin group и source IPv4 доступный извне.
3. HTTPS origin certificate валиден для origin host/SNI; безопасный reverse proxy с запретом cache, проверками Host/path/method, ограниченными логами и upstream protection.
4. Xray на HSHP с зафиксированной совместимой версией, отдельным XHTTP inbound и выбранным VLESS security mode. Никаких изменений текущего HSHP в этом этапе подготовки.
5. Client Xray/libXray с соответствующей pinned version и тестовой конфигурацией без секретов в отчетах.

## План испытания Astra после отдельного GO

### A6.0 — документальная поддержка до создания ресурса

- Поддержка письменно подтверждает конкретные POST/GET semantics, websocket/long response, maximum header/body, request/response buffering, idle and total timeouts, concurrent/rate limits, range/stream behavior, cache bypass и возможность требуемых custom headers.
- Согласовать тариф, стоимость теста и domain. Без ответа — сохранить NO-GO, перейти к self-managed HTTPS relay/другому пути.

### A6.1 — лабораторный профиль без production изменений

- В отдельной тестовой среде создать временный ресурс только после владельческой авторизации/бюджета.
- Начать с POST stream, затем отдельно `packet-up` GET headers. Проверить header integrity/size, статус, latency, packet loss, поведение при нескольких часах, reconnect, concurrent sessions и cache poisoning/isolation.
- Захватить client/origin журналы с редактированием секретов; проверить CDN cache off. Проверить client TLS и независимое VLESS end-to-end encryption с отрицательным тестом несовпадения ключа.
- Провести полный TUN тест: IPv4/IPv6, UDP (если заявляется), DNS, двусторонний произвольный payload, 60+ минут, переключение Wi-Fi→LTE, отказ edge/origin, корректное fail-closed.
- Повторить на нескольких сетях и профилях. Сравнить baseline Direct/обычный Xray; измерить cost units и реальный трафик.

## GO / NO-GO

**GO только если** (a) Yandex подтверждает нужные methods/streams в письменном ответе, (b) лимиты подходят measured XHTTP headers and live sessions, (c) полный VPN payload стабилен на target networks/device, (d) cache не выдаёт чужие/stale packets, (e) end-to-end encryption верно проверено, (f) цена/условия одобрены владельцем, (g) fail-closed и аварийный stop проходят испытания.

**NO-GO** при запрете POST и неподходящем GET; неизвестном header limit; response buffering/idle timeout, обрывающем XHTTP; CDN кешировании/нормализации, нарушающем sequence; невозможности обеспечить нужный Xray/VLESS режим; недоказанной двусторонней передаче; неприемлемой цене. HTTP handshake — только один сигнал и не критерий GO.

## Стоимость и альтернатива

Считать после тестового прогона: тарифный объём выходящего CDN трафика + число запросов + исходящий трафик/вычисления origin + домен/сертификат/monitoring; XHTTP packet-up может увеличить request count. В документе нет числовой оценки без выбранного региона, тарифной страницы и workload.

Альтернативы для изучения: прямой Xray endpoint; пользовательский HTTPS reverse relay без CDN; SOCKS5/HTTP CONNECT; собственный relay на контролируемом сервере; другой CDN после проверки той же method/stream policy. Не гарантировать обход фильтра или allowlist ни для одного пути.
