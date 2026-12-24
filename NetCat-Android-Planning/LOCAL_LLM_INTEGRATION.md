# Локальная Qwen / llama.cpp интеграция

## Состояние на дату подготовки

Владелец сообщил: Ubuntu + llama.cpp, NVIDIA RTX 3090 24 GB, 128 GB RAM, модельное имя `Qwen3.8 Flash Next UD-IQ4_XS`. Это пользовательские сведения, не проверенные на сервере. Host/IP, port, model alias, endpoint auth, context limit, llama.cpp build, throughput и retention неизвестны. `/v1/models` не вызывался, потому что адрес не предоставлен. Не сканировать локальные сети и не менять Qwen конфигурацию.

## Рекомендуемое место в процессе

```mermaid
flowchart LR
  A[Astra / developer] --> TR[Allowlisted Task Router]
  TR -->|sanitized bounded request| Q[Private llama-server]
  Q -->|draft| V[Schema / diff / tests / source review]
  V --> A
  A -->|final decision| H[Human reviewer]
```

Подходящие задачи: анализ маленьких синтетических участков кода; заготовки unit tests; классификация очищенных ошибок; черновики документации; JSON syntax/schema diagnostics; summary длинных non-secret отчетов; поиск явного mismatch требований. Не делегировать криптографическое одобрение, engine correctness, permissions, production routing/security decision или самостоятельные изменения файлов.

## API и ограничения

Официальный `llama.cpp` server документирует OpenAI-compatible `GET /v1/models` и `POST /v1/chat/completions`: [llama.cpp server README](https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md), доступ 2026-11-04. Совместимость endpoint не доказывает текущий локальный build, параметры/имя модели или auth. Проверка `/v1/models` допустима только после владельческого указания известного host/port и при read-only доступе без обхода секретов.

До подключения выяснить: LAN/VPN route, HTTPS/сертификат, authentication, `--alias`/model id, context configuration, server version/build, timeout, output constraints, retention/logging, firewall exposure, whether API reachable only on private network. Не публиковать endpoint в Internet. Android app не должна зависеть от LLM для VPN работы.

## Граница данных

Запрещено отправлять: UUIDs/tokens/private keys/passwords/subscription URL, real endpoint IP/domain, raw user logs/configurations, personally identifiable device info. Router требует allowlisted file/field selection, redaction preview, size/token budget, no hidden prompt. Для security/network issue использовать синтетическое значение. Model output label `untrusted draft`.

## Проверка ответа и циклы

- Структурированные tasks с expected output schema; reject invalid JSON/schema and overlong output.
- Кодовый draft проходит обычное code review, compilation/tests/security analysis; модель не запускает команды и не пишет файлы.
- Один delegated request может получить не более одного bounded retry, затем Astra/manual fallback; no recursive Qwen↔Astra loop.
- Router задаёт per-task context token cap, timeout, max output, concurrency=1 initially, quotas configured from observation; exact values after endpoint/context disclosure.
- При offline/auth error: fail closed for delegation, continue manual work; VPN runtime unaffected.
- Audit record stores task ID, sanitized input digest, timestamp, model alias/version if available, outcome; no raw sensitive input.

## Практическая оценка

RTX 3090 and RAM alone do not establish actual latency/throughput for this quantization/context. Measure on owner-operated endpoint: first-token latency, tokens/sec, concurrent requests, context cutoff, GPU/RAM load and failure modes. Do not assume commercial service guarantees.
