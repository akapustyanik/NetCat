# Connection Manager: состояния и восстановление

## Модель

Сохраняются два независимых значения: **UserIntent** (`Off`/`On`) и **ObservedState**. Любая async операция получает монотонный `sessionGeneration`; завершение старого generation не имеет права менять текущую сессию. Coordinator — единственный владелец переходов и TUN/engine.

## Состояния

| Состояние | Значение |
|---|---|
| Disconnected | UserIntent Off, TUN/engine закрыты |
| Starting | проверяется consent, FGS и физическая Network |
| Connecting | endpoint/proxy handshake и TUN/core startup |
| Connected | engine и туннель подняты, payload probe прошёл |
| Degraded | соединение отвечает, но качество ниже согласованного порога или частично отказало |
| TestingFallback | исходный путь не подтверждён, изолированно пробуется candidate |
| SwitchingTransport | последовательный handoff после проверки candidate |
| Recovering | повторное подключение/повторный запуск с ограниченным backoff |
| Blocked | доказанная невозможность текущей цепи или системная блокировка; ON intent остаётся |
| Failed | ошибка, требующая явного выбора/исправления; ON intent сохраняется до пользователя выключит |
| Stopping | сериализованный teardown |

## Переходы

| От → к | Условие | Ошибка / действие |
|---|---|---|
| Disconnected → Starting | пользователь включил, consent разрешён | denied → Failed/Disconnected с причиной; не запрашивать бесконечно |
| Starting → Connecting | FGS и физическая network готовы | нет network → Recovering; без TUN plaintext |
| Connecting → Connected | VPN route установлена, engine ready, bidirectional payload подтверждён | только handshake → Connecting/Degraded, не Connected |
| Connecting → Recovering | timeout, DNS/TCP/TLS/auth/fd ошибка | классифицировать слой; закрыть generation |
| Connected → Degraded | один probe потерян, payload/latency ухудшились | одна ошибка не переключает транспорт |
| Degraded → Connected | минимум N успешных probe за hysteresis | N и окна определить baseline A10 |
| Degraded → TestingFallback | порог отказов превышен, auto-switch включён, альтернативы разрешены | если выключен — Recovering/Blocked; Direct не добавлять автоматически |
| TestingFallback → SwitchingTransport | candidate прошёл auth + payload + policy checks | не прошёл → следующий candidate или Recovering |
| SwitchingTransport → Connected | handoff успешно применён и новое поколение подтверждено | иначе восстановить предыдущую безопасную сессию либо закрыть TUN; не Direct |
| Any active → Recovering | physical network lost/changed, process/engine failure | retain UserIntent On; invalidate stale callbacks; bounded retries |
| Recovering → Connecting | сеть появилась или cooldown истёк | backoff+jitter, max cadence |
| Recovering → Blocked | нет разрешённой chain / lockdown / permission revoked | ждать события/пользователя, не busy loop |
| Any → Stopping → Disconnected | UserIntent Off | отменить work, stop engine, close fd, remove notification |
| Any active → Failed | hard validation/security invariant failure | secure teardown; требовать user action |

## Отдельные наблюдения вместо «причины»

| Слой | Наблюдение | Допустимое UI утверждение |
|---|---|---|
| Link | default Network absent/capabilities lost | «Физическая сеть недоступна» |
| DNS endpoint | resolver error/timeout | «Имя сервера не разрешилось через выбранную сеть» |
| TCP | connect timeout/refused/reset | «TCP до endpoint не установился» |
| TLS | cert/handshake alert/timeout | «TLS рукопожатие завершилось ошибкой» |
| Proxy | SOCKS reply/auth/CONNECT status | «Промежуточный proxy отклонил соединение» |
| VPN auth | core-specific protocol response | «VPN endpoint не принял аутентификацию» |
| Dataplane | handshake OK, inner payload fails | «Сессия поднята, но данные не проходят» |
| DNS user traffic | answer seen through TUN check | «Проверка DNS через VPN прошла/не прошла» |
| Filtering | several observable failures | «Путь недоступен в этой сети»; DPI inference only as likelihood |

Ошибку проверки TLS certificate нельзя переименовывать в «провайдер блокирует»; это может быть неверный сертификат, неверный hostname или MITM.

## Повторные попытки

Использовать capped exponential backoff с jitter, сброс после подтверждённой стабильной сессии, единый лимит частоты на физическую network, coalescing одинаковых событий, отмену probes при stop/change. Настраиваемые значения получить из A10 данных. Не выполнять параллельные конкурирующие переподключения. Fallback требует user consent по опции авто-переключения и заранее видимого порядка.

## Fail-closed контракт

VPN-required сохраняется как отдельная политика. Если endpoint/chain не работает, TUN остаётся на блокирующем маршруте, либо приложение корректно закрывает VPN так, чтобы Android lockdown заблокировал сеть. Без lockdown закрытие TUN само по себе может открыть сеть; требуется проверить поведение, не заявлять внутреннюю защиту без факта. Для P0 нужен внешний leak test и рекомендация включить Always-on + Block connections without VPN. Исключения per-app показаны явно.

## Псевдологика решений

```text
on event:
  if event.generation != currentGeneration: ignore
  record(redacted evidence)
  if UserIntent == Off: stop idempotently
  if security invariant failed: teardown; Blocked/Failed
  else if enough consecutive failures:
    try only explicitly allowed candidate chains serially
    accept only after payload + route policy verification
  else schedule one bounded retry with jitter
```

## Метрики и приёмка

Собирать session duration, reconnect time, payload success, transition count, stale callback drop count, DNS/IP leak findings, probe energy. A10 выбирает thresholds на реальном S23 baseline; не использовать универсальные числа без измерения. Критерий приёмки: ни один отказ не переводит ON session в прямой пользовательский интернет; stale generation не переоткрывает старый core; repeated start/stop не создаёт две TUN-сессии.
