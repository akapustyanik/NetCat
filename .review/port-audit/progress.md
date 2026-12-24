# Port-hierarchy audit — лог workstream'а

(Отдельный workstream от traffic prioritization. Источник: `.review/TASK-PORT-HIERARCHY.md` (хэндофф другой сессии, 2026-12-18) + сообщение пользователя. Полные детали — в `.superpowers/sdd/2026-12-17-traffic-prioritization/progress.md` и compressed-блоках сессии.)

## Статус
- 2026-12-18: задача принята. Фаза 1 — АУДИТ: DISPATCHED (general-агент, модель qwen4-dealignai, session `ses_d7a22689dffeFNOg8XC5BLEtY8`). Ожидаемый результат: `.review/port-audit/findings.md` + отчёт ≤25 строк. Не поллить.
- Фаза 2 — дизайн фикса: после возврата аудита, через skill brainstorming (дизайн-документ здесь же).
- Фаза 3 — реализация (TDD, NO-COMMITS): ПОСЛЕ closure T10 (общие файлы RouterService.cs / PortStartup.cs / SingBoxConfig.cs — риск конфликтов в uncommitted-дереве).

## Instructions пользователя (дословно)
- «можешь передать эту проблему агентам либо выполнить сам, тебе нужно пересмотреть всю структуру netcat и посмотреть разделение портов, вместе с недавним переносом портов discord в этот диапозон»
- Исходное наблюдение (цитата из отчёта §5e): «в этом диапозоне портов недавно был передён discord udp» — помечено unverifiable, аудитору на проверку.
- Acceptance criteria (отчёт §5): ядро стартует независимо от dynamic range хоста; фикс-порт в reserved-блоке → детект+рекавери (без тихого Degraded-цикла); port map соответствует коду; без ручного host-tuning; фикс проверен на воспроизведённом конфликте.

## Быстрая верификация контроллера (2026-12-18, до диспатча)
- Root cause «ownership-vs-bindability gap» — ПОДТВЕРЖДЕН по коду: RouterService.cs:553-556 (LocalListener.Owner = GetExtendedTcpTable, слеп к WinNAT/HNS reservations → зарезервированный безвладельцевый порт выглядит «свободным» → нет реаллокации → sing-box single-shot FATAL 10013).
- Текст UI «после 100 попыток (заняты: 0; запрещены: 100; Winsock 10013)» — побайтово PortStartup.cs:166 (BindTcpUdpCore: случайный выбор 49152-65535, 100 попыток, без :0-fallback) — ДРУГОЙ аллокатор, чем путь 10808. Согласование двух проявлений — задача аудита.
- Discord: правило port_range ["19294:19344","50000:50100"] (SingBoxConfig.cs:223) введено c6673dc (2026-09-21, Release 1.0.0-beta), не менялось (git log -S); uncommitted-дерево discord-правок не содержит. Хост: administered exclusions 50000-50059 (TCP и UDP) — пересечение с диапазоном аллокатора NetCat 49152-65535 → «разделение портов»: кто какой диапазон держит.
- Состояние хоста (пробы 2026-12-18): dynamicport tcp/udp = 49152/16384 (дефолт); exclusions TCP: 1462, 5357, 13508, 50000-50059; UDP: 50000-50059; TCP 10808 LISTEN PID 29780 (sing-box работает), UDP 10808 свободен. Workaround в силе.
- Гипотеза согласования проявлений (аудитору на проверку по diagnostic.log): дефолтный диапазон + большие HNS/WinNAT-резервации → BindTcpUdp 100/100 forbidden; перенесённый диапазон 10000-49151 + блок 10543-11942 → фикс 10808 single-shot FATAL.
- Lead'ы по discord: кто добавил exclusions 50000-50059 (скрипты репо? код NetCat? вручную?); DiscordVoiceNudger.cs (двигает ли udp-сокеты discord в рантайме); что сломается при утере exclusions.

## Заметки
- Агент mapper (.opencode/agents/mapper.md) — read-only (edit/shell/subagent deny), без pinned model: пригоден для orient, но не для host-проб; аудит диспатчнут как general+qwen4-dealignai (standing-правило юзера: все агенты = qwen4-dealignai).
- Ограничения аудитора: read-only кроме findings.md; no build/test (гейт T10 использует сборку); netsh только show; секреты не читать/не цитировать (gateway.json, configs.txt, *.ovpn, *.nckey, *.pfx, .env*).