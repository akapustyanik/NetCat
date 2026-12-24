# NetCat Android — пакет предпроектной подготовки

**Срез исследования:** 4 ноября 2026, Europe/Moscow.  
**Статус:** Partially Complete.  
**Область:** документация и архитектурная подготовка; разработка приложения не начиналась.

Этот каталог содержит техническую основу будущего отдельного Android-приложения NetCat Android. Главный вход — [PREPARATION_REPORT.md](PREPARATION_REPORT.md); последовательность исполнения — [ASTRA_EXECUTION_PLAN.md](ASTRA_EXECUTION_PLAN.md), а [ASTRA_START_PROMPT.md](ASTRA_START_PROMPT.md) предназначен для будущего отдельного запуска Astra.

## Навигация

| Тема | Документы |
|---|---|
| Цели и требования | [PROJECT_VISION.md](PROJECT_VISION.md), [REQUIREMENTS.md](REQUIREMENTS.md) |
| Текущий Windows-проект | [EXISTING_NETCAT_AUDIT.md](EXISTING_NETCAT_AUDIT.md) |
| Android и VPN-движок | [ANDROID_PLATFORM_RESEARCH.md](ANDROID_PLATFORM_RESEARCH.md), [VPN_ENGINE_COMPARISON.md](VPN_ENGINE_COMPARISON.md), [SYSTEM_ARCHITECTURE.md](SYSTEM_ARCHITECTURE.md) |
| Транспорты и восстановление | [TRANSPORT_ARCHITECTURE.md](TRANSPORT_ARCHITECTURE.md), [YANDEX_CDN_FEASIBILITY.md](YANDEX_CDN_FEASIBILITY.md), [CONNECTION_STATE_MACHINE.md](CONNECTION_STATE_MACHINE.md) |
| Данные, интерфейс и безопасность | [PROFILE_SCHEMA_DESIGN.md](PROFILE_SCHEMA_DESIGN.md), [UI_UX_SPECIFICATION.md](UI_UX_SPECIFICATION.md), [SECURITY_THREAT_MODEL.md](SECURITY_THREAT_MODEL.md) |
| LLM, тестирование и лицензии | [LOCAL_LLM_INTEGRATION.md](LOCAL_LLM_INTEGRATION.md), [TEST_STRATEGY.md](TEST_STRATEGY.md), [DEPENDENCIES_AND_LICENSES.md](DEPENDENCIES_AND_LICENSES.md) |
| Управление исполнением | [RISK_REGISTER.md](RISK_REGISTER.md), [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md), [DECISION_LOG.md](DECISION_LOG.md), [IMPLEMENTATION_ROADMAP.md](IMPLEMENTATION_ROADMAP.md), [ASTRA_EXECUTION_PLAN.md](ASTRA_EXECUTION_PLAN.md), [ASTRA_START_PROMPT.md](ASTRA_START_PROMPT.md) |

## Правило достоверности

Факты помечены **Verified** (официальный документ/исходник или локальное чтение), **Likely** (обоснованная архитектурная оценка), **Experimental** (требует интеграционного теста) или **Blocked** (нужен доступ/решение владельца). Ссылка на существующую документацию не означает, что соответствующая схема испытана на NetCat Android. Все технические версии и изменяемые правила следует перепроверить на A0/A2 перед фиксацией зависимостей.

## Ограничения подготовки

Рабочее дерево Windows NetCat уже содержит многочисленные локальные изменения. Они не менялись. Созданы только эти Markdown-документы. Не создавались проект Android/Gradle, код, APK, CDN-ресурсы, DNS-записи, серверные конфигурации и обращения к локальной Qwen. Тесты и сборки не запускались.

Подтверждённая облачная реализация CDN и полный двусторонний VPN-трафик через неё остаются **Experimental/Blocked**; сведения о локальном Qwen endpoint отсутствуют. Эти ограничения и необходимые критерии решения перечислены в соответствующих документах.
