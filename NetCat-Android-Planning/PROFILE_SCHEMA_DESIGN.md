# NetCat Profile Schema v1

## Цель и совместимость

Схема — платформонезависимое логическое представление, а не снимок Windows `Profile` и не сырая конфигурация Xray. Канонический файл JSON, `schema: "netcat.profile"`, `schemaVersion: 1`; строгая валидация, лимит размера, allowlist типов и версионируемые миграции. Для каждого движка — генератор runtime config только после проверки capability.

## Логические разделы

| Раздел | Данные |
|---|---|
| identity | UUID profileId, name, optional labels, created/updated |
| protocol | protocol ID/version-independent properties: server hostname/IP, port, transport capabilities |
| security | TLS mode, SNI/serverName, certificate validation always-on, ALPN where supported, REALITY properties, VLESS encryption reference if supported |
| transport | XHTTP/WS/gRPC/TCP/etc fields with explicit mode; not raw user JSON |
| chain | ordered proxy hops, each with scheme/address/port/auth secretRef/dns mode |
| engineHints | preference/required capabilities, optional version constraints; never arbitrary binary path or downloaded executable |
| routePolicy | global/rules/allowlist/blocklist, per-app package IDs, domain/IP rules, fallback action |
| dns | resolver mode, endpoint, routing rule, block/leak policy |
| secrets | references only: UUID + kind; encrypted vault stores values |
| provenance | import source kind, timestamp, source app/version, redacted warnings |

## Условный пример (синтетический, без ключей)

```json
{
  "schema": "netcat.profile",
  "schemaVersion": 1,
  "profileId": "UUID",
  "name": "Home VLESS",
  "endpoint": {"protocol": "vless", "host": "vpn.example.invalid", "port": 443},
  "security": {"tls": {"enabled": true, "serverName": "vpn.example.invalid", "verifyCertificate": true}, "reality": null},
  "transport": {"type": "tcp", "parameters": {}},
  "credentialRef": {"kind": "vless-uuid", "secretId": "UUID"},
  "chain": [],
  "enginePreference": "xray",
  "routePolicyId": "UUID",
  "schemaExtensions": {}
}
```

Это иллюстративная структура, не окончательная машинная схема; до A3 сверить поля Xray/libXray и импортные форматы. Синтетическое имя `.invalid` не является реальным сервером.

## Типы и валидация

- ID каждого протокола/транспорта известен и версионирован; неизвестный тип — отказ с понятной ошибкой.
- Port 1..65535; ограниченные длины hostname/tag/credential metadata; отказ на дубликат ID и циклы chain.
- TLS certificate validation нельзя отключать. Если источник описывает insecure TLS — импортируется как ошибка или неактивный warning profile, не auto-connect.
- UUID, private keys, passwords, subscription bearer URLs не должны попадать в обычное JSON export. `secretRef` без значения не раскрывает secret.
- UI валидирует SNI/ALPN/REALITY combinations по возможностям выбранного движка. Неподдерживаемое поле вызывает blocked capability, не молчаливое удаление.
- Лимит импортного документа: начать с ≤8 MiB как локальный precedent, пересмотреть после threat review; ограничить количество элементов, JSON depth, decompression ratio, QR size.

## Маршрутные правила

Общие типы `domain`, `domainSuffix`, `exactDomain`, `ipCidr`, `appPackage`, `port`, `networkType`; target `vpn`, `direct`, `block`. Windows `process`, `.exe path`, GeoSite/GeoIP являются platform extensions и не подразумеваются доступными. При порядке правил задать явное first-match/priority semantics и приоритет block; геоданные отдельны по лицензии/версии.

## Secret store / перенос

На Android случайный data-encryption key хранится/оборачивается Android Keystore AES-GCM key; ciphertext + nonce/tag в app-private storage. Keystore key может быть hardware-backed, но наличие TEE/StrongBox не гарантировано: запрашивать характеристики и корректно деградировать. Для export создать encrypted bundle через современный password-derived KDF и AEAD с documented parameters/version; никакой unencrypted secret export по умолчанию. Повторная аутентификация/биометрия — продуктовая опция, не единственный доступ к VPN при reboot.

Windows DPAPI-blob непереносим. Cross-platform export — либо безопасный plaintext profile без secrets + отдельный зашифрованный bundle, либо encrypted portable package, который пользователь расшифровывает целевой платформой. Никогда автоматически не синхронизировать secretRefs между несвязанными хранилищами.

## Импорт и Windows bridge

Pipeline: sniff format → size limits → parse in isolated data model → validate each item → map known fields → compatibility report → user preview → write atomically. Поддержать URI VLESS/VMess/Trojan/Shadowsocks и подтверждённые JSON/YAML/subscription subsets; `.ovpn` пока out-of-scope Android MVP до engine decision. QR равен обычному importer input с меньшим size cap. В подписках ограничить redirects/host/private IP response, TLS validation, payload size, refresh frequency и не применять удаление профилей по неполной/ошибочной выдаче.

Windows export адаптер должен читать текущую модель и сформировать Schema v1; для неизвестного сырого `OutboundJson` выдавать report и исключать secret values по умолчанию. Не изменять Windows исходники в рамках текущей подготовки.

## Миграции

Каждый migration `N → N+1` детерминирован, атомарен, сохраняет backup, отвергает data-loss без user confirmation. Хранить исходный version и migration history, но не дублировать секреты. В будущем поддержать downgrade только через encrypted backup; schema v1 не фиксирует каждую реализационную структуру JSON forever.
