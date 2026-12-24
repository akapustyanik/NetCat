# Аудит Windows NetCat

**Дата чтения локального состояния:** 4 ноября 2026. Только read-only. Исходники не менялись.

## Две проверенные точки

- Локальный git: ветка `codex/NetCat-android`, HEAD `b435190f3e76f22cff7230b8704732122c3908c3` (`fix: Candidate32 restricted journal shell handoff`, 2026-09-28). Рабочее дерево содержит много modified tracked и untracked файлов. Эта ветка и локальные изменения сохранены как есть.
- Локальный README в рабочем дереве называет пакет `NetCat-v1.0.4-win-x64.zip`, Windows 10/11 x64 и .NET SDK 8.0.425. Публичная страница GitHub на 2026-11-04 уже показывает README с v1.0.5. Это не тот же снимок, поэтому выводы ниже относятся к локально прочитанному дереву, если не сказано иное. Источник: [публичный репозиторий](https://github.com/akapustyanik/NetCat), просмотр 2026-11-04.

## Архитектура и полезные идеи

Локальная структура разделяет `NetCat.Core`, `NetCat.Engine`, `NetCat.Network`, UI, updater. `Models.cs` содержит модели профилей/правил/подписок и desired runtime state. `ProfileImporter.cs` распознаёт Xray/sing-box JSON, ссылки, Base64/YAML/subscription и `.ovpn`; допустимый размер входа ограничен 8 MiB. Импортёр имеет набор типов outbound `vless, vmess, trojan, shadowsocks, hysteria2, tuic, naive, socks, http` и проектирует только часть исходных полей. Это не переносимый Android контракт.

`RoutingRule` различает Domain, ExactDomain, Process, ExecutablePath, IpCidr, GeoSite, GeoIp, с target Direct/Vpn/OpenVpn/Block. Windows process/path routing невозможно напрямую отождествить с Android per-app VPN: переносить следует смысл правила и явное отображение возможностей, но не OS-specific поля.

`VpnHealthMonitorService.cs` показывает полезные шаблоны: контролируемый интервал, отсутствие перекрывающихся проб, revision token для защиты от устаревших действий, подтверждение кандидата перед auto-switch и защита решения текущим intent. На Android надо заново спроектировать под `VpnService`, callbacks и процессы, а не портировать код.

## Сильные стороны как источник требований

- Бизнес-уровневое разделение профиля, правил, подписки и runtime намерения.
- Импорт с поэлементными ошибками и ограничением размера.
- Диагностика прохождения трафика отдельно от простого измерения задержки.
- Кандидатный профиль/подтверждение перед автопереключением.
- Версионирование settings и предупреждения безопасности.
- История состояния и владельцев системных операций — полезная концепция для Android lifecycle.

## Не копировать в Android

- Windows TUN/WinDivert/OpenVPN driver/Zapret/native service и elevated/admin privilege model.
- Windows DPAPI-зависимую защиту или локальный формат настроек целиком.
- `Process`/путь `.exe` как эквивалент Android app UID.
- Сырой `OutboundJson` как устойчивый общий формат, а также «выбрать ядро» как доверенный текст из импортируемого файла.
- Любые обновляторы/пакеты бинарных модулей без новой Android supply-chain модели.

## Вывод совместимости

Зафиксировать **NetCat Profile Schema v1** как независимый версионированный контракт с возможностями и secret references. Начать с явного отображения распространённых полей VLESS TLS/REALITY и transports. Экспорт из Windows должен быть будущей согласованной функцией; для несовместимых параметров выдать список потерь и требовать подтверждения.

## Источники

- Локальные файлы: `README.md`, `THIRD_PARTY_NOTICES.md`, `src/NetCat.Core/Models.cs`, `src/NetCat.Engine/ProfileImporter.cs`, `src/NetCat.Network/VpnHealthMonitorService.cs` в ревизии выше.
- Публичная страница, проверена 2026-11-04: [akapustyanik/NetCat](https://github.com/akapustyanik/NetCat). Публичная страница не использовалась как заменитель локальной рабочей копии.
