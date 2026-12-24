# Нерешённые вопросы владельца

Эти вопросы влияют на scope, выбор поставки или разрешение внешней среды; остальные инженерные детали Astra может решить и записать в ADR.

| ID | Вопрос | Почему влияет | Предлагаемый срок |
|---|---|---|---|
| OQ-01 | Проект предназначен только для sideload/personal use или планируется Google Play distribution? | target SDK, FGS declaration, policy disclosure, release/license workload | До A0 |
| OQ-02 | Подтверждён ли продуктовый минимум Android API 26? | поддерживаемая база и тестовая матрица; API37 local network permission | До A0 |
| OQ-03 | Какие протоколы обязательны в первом релизе: VLESS TLS, REALITY, XHTTP, VMess/Trojan/Shadowsocks? | engine version/config surface и сроки A2/A3 | До A2 |
| OQ-04 | Предоставит ли владелец изолированный тестовый Xray endpoint/профиль и разрешение на тестовый трафик? | без него нельзя принять core + real payload | До A2 |
| OQ-05 | Есть ли письменный ответ поддержки Yandex о POST, GET headers, long-lived streaming, header limits, cache bypass и pricing? | обязательный CDN gate; сейчас неизвестно | До любого A6 cloud action |
| OQ-06 | Подтверждены ли домен, права на DNS и бюджет тестового Yandex resource? | hostname immutable after resource creation; billing | До A6 authorization |
| OQ-07 | Что означает локальное сокращение HSHP и есть ли у владельца разрешение менять этот origin? | endpoint ownership, availability, IPv4, TLS setup | До A6 server work |
| OQ-08 | Указать точный LAN/VPN URL, port, auth policy, model alias и llama.cpp build Qwen? | только для будущей безопасной read-only availability check | До A9 |
| OQ-09 | Разрешает ли владелец TLS Tor/Orbot SOCKS mode как optional integration, и установлен ли Orbot? | local proxy lifecycle/UX; нельзя сосуществовать как две VPN | Перед A5 Tor |
| OQ-10 | Какие профили и поля Windows требуется переносить в первую очередь? | Schema v1 interoperability scope | До A3/A11 |
| OQ-11 | Должны ли per-app exclusions/direct routes быть доступны в MVP? | исключение может обойти туннель; security UX | До A4 |
| OQ-12 | Кто принимает решения по GPL/extra-condition dependencies и потенциальной публикации? | sing-box source/terms and trademark review | До включения sing-box |
| OQ-13 | Какой UX восстановления нужен при включённом lockdown и при kill/force-stop? | политика system settings vs app recovery expectation | До A1 |
| OQ-14 | Согласовать ли измеряемые baseline/performance and battery thresholds на S23 Ultra? | критерии стабилизации должны быть воспроизводимы | До A10 |

Не отправлять владельцу повторные вопросы, если ответы уже появились в последующих решениях/проектной задаче. Наличие вопроса не блокирует независимые документы или A0 bootstrap, но соответствующий этап не считается принятым без ответа.
