# Архитектура транспортов

## Сущности

- **VPN Endpoint:** конечный сервер и протокол (например, VLESS на HSHP).
- **Transport hop:** путь от клиента к следующему узлу (physical Direct, SOCKS5, HTTP CONNECT, relay, CDN, Tor SOCKS).
- **Route policy:** статическое предпочтение/разрешённые цепочки, заданное пользователем.
- **Capability:** свойства протокола и hop (TCP, UDP relay, DNS, auth, TLS behavior).
- **Health:** наблюдения отдельной попытки с временем, сетью и слоем проверки.
- **Chain:** упорядоченные hop-ы; endpoint не входит в список как transport.

Пример: `Android → SOCKS5 → Xray VLESS endpoint`. Сокет до первого hop защищается Android `VpnService.protect()` и выбирает физическую `Network`; трафик приложений при этом остаётся в TUN и идет через VPN core.

## Матрица транспортов

| Путь | Соединение / зависимости | Протоколы | Готовность и traffic check | Отказ и безопасность |
|---|---|---|---|---|
| Direct | Защищённый TCP/UDP socket на физической Network | Зависит от VPN endpoint/core | DNS + TCP/TLS + engine auth + TUN payload; каждый слой отдельно | Не означает обход фильтра; никакой app traffic Direct fallback при VPN-required |
| SOCKS5 | Защищённый клиентский socket к proxy; RFC1928 greeting/auth/connect | TCP обычно; UDP только если proxy/server и приложение поддерживают UDP ASSOCIATE | Проверить auth, CONNECT и UDP ASSOCIATE отдельно | Пароль secret ref; DNS remote vs local явно; proxy видит destination metadata если outer encryption отсутствует |
| HTTP CONNECT | CONNECT tunnel через HTTPS proxy либо доверенную сеть | TCP streams; UDP только расширениями, не предполагать | CONNECT 200 плюс реальный TLS/core payload | TLS cert validation обязателен; proxy credentials не в URI/logs |
| Собственный HTTPS relay | Клиентский TLS к контролируемому reverse relay → upstream core | Реализация зависит от протокола relay | Требуются двусторонний payload/stream и timeouts/backpressure tests | Relay видит TLS content после termination, если end-to-end layer отсутствует; maintenance/cost |
| Yandex CDN | HTTPS front → Yandex edge → origin; хост/сертификат/методы/cache policy | HTTP only as configured; transport profile experimental | Только после POST/GET/header/stream approval и полноценного XHTTP test (см. Yandex doc) | Edge terminates TLS; separate VLESS crypto required for end-to-end payload secrecy |
| Tor via Orbot SOCKS | Android app TCP socket к разрешённому локальному Orbot SOCKS proxy | TCP streams, DNS через Tor SOCKS remote names; SOCKS UDP/BIND не поддержаны Tor | Orbot SOCKS ready, SOCKS CONNECT, core auth, real payload | Orbot VPN mode conflicts with one-VPN limit; no UDP/QUIC guarantee |
| Встроенный Tor | Отложено; bootstrap, circuit lifecycle, proxy APIs, licensing, battery | Tor semantics; likely TCP focus | Отдельный R&D | Не MVP; больший attack surface/maintenance |

Tor SOCKS ограничения: [Tor SOCKS extensions](https://spec.torproject.org/socks-extensions), проверено 2026-11-04. Запросы hostname должны доходить до Tor resolver; локальное предварительное DNS разрешение может обойти предполагаемую приватность. Android может ограничить local network endpoint для target API 37; проверить loopback/LAN поведение согласно платформенным правилам.

## Цепочки и правила

Представить цепь как DAG, но в MVP разрешить только простую упорядоченную цепочку без branching. Валидатор отклоняет цикл, несовместимые hop capabilities, неизвестную аутентификацию и UDP requirement без подтверждённого UDP канала. Пример допустимой модели: `Physical network → SOCKS5 → VLESS`. Пример пока не гарантируется: `Tor SOCKS → Hysteria2/QUIC`.

Каждый hop описывает `protocol`, `address`, `port`, `tlsMode`, `secretRef`, `dnsMode`, `supportsTcp`, `supportsUdp`, `connectTimeout`, `keepAlivePolicy`. Не сохранять поддельный `supportsUdp=true` по названию proxy; значение должно приходить из protocol capability/version и проверяться runtime.

Выбор транспорта детерминирован: ручной приоритет пользователя > fallback list; auto-selection оценивает только пользовательски разрешённые цепи. Измерение latency — не доказательство прохождения приложения. Сохранить причину, тестовые слои и данные физической сети; избегать частых проб.

## Приоритеты и восстановление

1. Основной транспорт пользователя.
2. Пользовательские разрешённые альтернативы в порядке приоритета.
3. Только после каждого candidate layered verification.
4. Не добавлять скрытый Direct в конец списка.
5. Возврат на основной путь — после нескольких успешных проверок и cooldown; пересоздание сессии с commit fencing.

Не задавать универсальные latency/throughput/энергетические оценки без измерения. Для каждой цепи сохранять median/tail latency, payload goodput, reconnect time, energy sample и packet loss на одних и тех же контрольных сетях.

## DNS и безопасность

Определить, кто резолвит имя каждого hop: Android physical DNS для первого hop (исключённый сокет), remote proxy DNS для конечного домена при наличии поддержки, VPN engine DNS для пользовательского трафика. Не отправлять VPN endpoint lookup в VPN DNS. Переключение network invalidates resolver caches. Сертификат TLS проверять по hostname/SNI; запрещено fallback на insecure TLS.

## Расширение

MVP делает Direct + VLESS; следом HTTP CONNECT/SOCKS5 chain. CDN и Tor — separate optional experimental adapters. Каждый адаптер согласует socket protection и TUN lifecycle, иначе отклоняется. Второй engine — независимо от transport, не дополнительный TUN.
