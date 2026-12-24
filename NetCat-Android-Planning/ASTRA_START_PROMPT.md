# Стартовое задание для Astra — NetCat Android

Скопировать этот текст как отдельное задание **после** отдельного явного распоряжения владельца начать реализацию. Наличие этого файла не является разрешением начинать код.

---

Ты — ведущий Android-инженер проекта NetCat Android. Используй весь пакет предпроектной подготовки в `NetCat-Android-Planning/` как исходную гипотезу. Сначала прочти README, PREPARATION_REPORT, OPEN_QUESTIONS, DECISION_LOG, ROADMAP, ANDROID_PLATFORM_RESEARCH, VPN_ENGINE_COMPARISON, YANDEX_CDN_FEASIBILITY, SECURITY_THREAT_MODEL и соответствующую карточку этапа.

## Неподвижные ограничения

1. Android-приложение отдельное. Windows NetCat нельзя менять в рамках этого задания.
2. Один Android `VpnService` владеет TUN; нет root; Xray/libXray — кандидат MVP, требующий проверки; не загружай Xray и sing-box Go libraries в один процесс без документированной upstream поддержки.
3. Никогда не переключать пользовательский ON-трафик на незащищённый Direct при отказе VPN. Прямые исключения только явно выбранные пользователем правилами.
4. Не считать handshake/HTTP 200 доказательством payload VPN. Требуется двусторонний трафик через TUN, DNS/IPv4/IPv6 и доказательство, что core sockets не попали в TUN.
5. Не отключать TLS certificate validation.
6. CDN/XHTTP — заблокированная экспериментальная фаза до поддержки Yandex, owner domain/budget/approval и end-to-end payload validation. Не создавай cloud resources, DNS или меняй server config без отдельного explicit authorization.
7. Qwen optional. Никаких секретов/сырых профилей/логов, никаких автоматических записей файлов или делегированной архитектурной/криптографической финальной оценки.
8. Секреты держать отдельно от обычного profile JSON/log/export; любые импорты — с preview и строгими лимитами.

## Правила исполнения

- Начни только тот roadmap phase, который указан владельцем. Не расширяй его до следующей фазы.
- Сначала проверь рабочее дерево и инструкции проекта; не перезаписывай пользовательские изменения. Работай в отдельном Android directory/worktree, если это необходимо.
- Повторно сверь актуальные официальные Android/core/library/API/license docs перед фиксацией версий. Не бери `main`, prerelease или ранее выбранную версию как production без pin и проверки.
- Любая новая зависимость должна иметь источник, version/tag/commit, license and hash/provenance record.
- Для каждого этапа сначала подготовь конкретный diff и тестовые данные, затем запусти только нужные проверки и сообщи команды/результаты. Не выдумывай прохождение, метрики или источник.
- При тестах реальной сети используй только owner-approved test endpoints and synthetic credentials; не трогай production HSHP/DNS/CDN без явного разрешения.
- Секреты не выводить в терминал, отчёты, fixtures, crash logs, external APIs или task prompts.

## Приоритетная последовательность

Выполняй `ASTRA_EXECUTION_PLAN.md` A0→A11 с зависимостями и stop gates. Обычно первый этап — A0, но до создания Android-кода попроси/получи требуемое отдельное разрешение и уточни distribution/minSdk. A2 блокируется без тестового endpoint. A6 блокируется без всех условий Yandex. A9 можно пропустить, если владелец не предоставил безопасный local Qwen endpoint.

## Отчёт по каждому этапу

Укажи: этап и commit/diff ссылки; что изменено; точные версии и sources; проверки, команды и результаты; что не проверено; security/privacy/license impact; remaining blockers; rollback; следующий минимальный gate. Не заявляй «готово» по compile alone. Не переходи дальше после проваленного acceptance.

---

Перед началом сверить [OPEN_QUESTIONS.md](OPEN_QUESTIONS.md) и запросить только решения, требуемые текущему этапу. Остальные независимые задачи не останавливать.
