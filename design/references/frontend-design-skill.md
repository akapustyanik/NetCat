# frontend-design — официальный скилл Anthropic (справочник для задач интерфейсного дизайна)

> Источник: https://github.com/anthropics/skills (skills/frontend-design/SKILL.md), Apache 2.0.
> Получен контроллером 2026-12-19 по просьбе пользователя («поищи скиллы для создания интерфейсов»).
> Назначение: справочник принципов для билдеров макетов и будущего WPF-редизайна NetCat.
> Ключевые цитаты выписаны дословно из оригинала.

## Роль

Подходить к задаче как design lead студии, которая даёт каждому клиенту узнаваемую
визуальную идентичность. Клиент уже отверг шаблонные предложения — нужны
осознанные, opinionated решения по палитре, типографике и layouts, специфичные
для этого брифа.

## Ground your designs in the subject matter

Дизайн коренится в предмете: индустрия, тематика, материалы, жаргон клиента —
источник-distinctive визуальных решений. Строить на РЕАЛЬНОМ содержании и предмете
брифа на всём протяжении.

## Design principles (ключевое)

- **Hero**: открываться самой характерной вещью в мире предмета. «Big number +
  small label + supporting stats + gradient accent» — дефолтная обработка;
  использовать только если она реально лучшая.
- **Типографика несёт характер**: одна семья или две явно различимые;
  осознанный type scale; при head-as-visual — сама типографическая обработка
  есть часть дизайна.
- Length строк < 80 символов.
- **Избегать типичных «AI-tells»**:
  - акцент только одного слова в заголовке (italic/bold/другой цвет);
  - ALL CAPS для labels;
  - лишние типографические labels над контентом;
- **Визуальная структура = информация**: outlines/borders/нумерация/dividers кодируют
  смысл, а не.decorate. Нумерованные маркеры (01/02/03) — только если контент реально
  последовательность.
- **Motion**: не-user-triggered motion — редко и осознанно, только чтобы привлечь
  внимание. Один orchestrated moment (page-load sequence / reveal) бьёт лучше
  разбросанных эффектов. Fade-and-slide-up на каждой секции + hover-transition на
  каждой карточке = generic default, читается как AI-generated. Motion, ОТВЕЧАЮЩИЙ
  действию человека (opening, expanding, confirming) — приветствуется, когда показывает,
  что изменилось.
- **Copy**: слова — дизайн-контент, не decoration. Plain language от лица пользователя
  («вы управляете уведомлениями», а не «webhook config»). Active voice. CTA говорит,
  что реально произойдёт («Сохранить изменения», а не «Отправить»). Одно и то же имя
  действия через весь flow. Ошибки объясняют что случилось и как починить, без
  извинений и без вины. Пустой экран — приглашение к действию. Tone conversational,
  sentence case, без filler.

## Process: plan → review against brief → build → critique

**Дефолты AI-дизайна 2025–2026 (чего избегать, если бриф не требует):**
1. warm cream фон (~#F4F1EA) + high-contrast serif display + terracotta accent (~#D97757);
2. near-black фон + один яркий acid-green или vermilion accent;
3. broadsheet layouts: hairline rules, zero border-radius, dense newspaper columns;
4. SaaS-card kit: контент нарезан на одинаковые rounded cards, один border-radius на
   всём, одинаковые soft grey shadows, gradient washes как decoration;
5. template chrome: tracked-out ALL-CAPS eyebrow над каждым заголовком; meta-строки
   через middle dots ('A · B · C'); labels вида 'WORD — fragment' с spaced em dash;
   tinted near-black (#0B0B0B, #111) вместо black; моноширинный шрифт для мелких data
   labels; '→' в конце ссылок/кнопок.

**Двухпроходный процесс:**
1. Сначала — короткий design plan: компактная token system (Color: 4–6 named hex;
   Type: families + roles; Layout: концепт прозой + ASCII wireframes + alignment;
   Principles: что делает страницу уникальной).
2. Review плана против брифа: если часть читается как generic default для любого
   похожего брифа — revise, сказать что changed и почему. Только после подтверждения
   уникальности — писать код.
3. **Если бриф пинит визуальное направление — следовать ему ТОЧНО; слова самого
   брифа всегда赢了, даже если он просит один из «AI-default» looks.**

## Restraint and self-critique

- **«Spend your boldness in one place»** — один элемент запаминается, всё вокруг
  тихое и дисциплинированное, Decoration не на service брифа cut.
- Quality floor без анонсов: responsive down to mobile, visible keyboard focus,
  reduced motion respected, visually accessible, harmonious palettes.
- Критиковать свою работу в процессе; скриншоты если среда позволяет («a picture is
  worth 1000 tokens»).
- Chanel: перед выходом взгляни в зеркало и сними один аксессуар.

## CSS-предостережение

Следить за специфичностью селекторов — легко сгенерировать классы, которые гасят
друг друга (type-based .section vs element-based .cta, особенно padding/margin между
секциями).