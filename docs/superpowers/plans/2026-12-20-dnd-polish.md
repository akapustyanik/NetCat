# DnD Ghost Snapshot Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Заменить упрощённый призрак перетаскивания (плоская карточка с заголовком) на пиксельный снимок реальной строки конфига + тень + подъём ~1.05, чтобы перетаскивание ощущалось как «строка, переносимая над остальными».

**Architecture:** Правка одного файла `RuleDragController.cs` (блок отрисовки призрака) + xunit-тесты через публичный API перетаскивания. Формула порога переключения НЕ меняется — симметрия доказана рантайм-тестом `YadroPriorityDragFlipThresholdIsSymmetric` (вверх 89px / вниз 88px при stride 88); жалоба пользователя на асимметрию — восприятие из-за слабого визуального отклика, и снимок строки его закрывает.

**Tech Stack:** C# / WPF (RenderTargetBitmap, DropShadowEffect), xunit, harness partial-class `Candidate32UiAuditTests` (Sta.Run, root, CloseTestWindow).

**Spec:** `docs/superpowers/specs/2026-12-20-dnd-polish-design.md`

## Global Constraints

- Без git-коммитов — состояние проверять на диске (гривое дерево ~462 файлов — норма).
- Формулу порога (`Preview`, вставка/сдвиги) не трогать: `YadroPriorityDragFlipThresholdIsSymmetric` — охрана, должна остаться зелёной.
- Lift = 1.05 (пользователь: «процентов на 5 больше»; сейчас 1.035). Уменьшение призрака отвергнуто.
- Снимок делается ОДИН раз на перетаскивание (ленивый кэш), не на каждое движение мыши (производительность).
- Снимок делается ДО скрытия исходной строки (Opacity=0, L265) и ДО трансформаций сдвига — иначе пустой/искожённый bitmap.
- Не трогать Tor/сетевой код (агент его владелец); хостовый NetCat PID 13444 не трогать; новых строк текста нет (язык UI не меняется).

## Review Focus

- Снимок после скрытия строки/после трансформаций → пустой или искажённый призрак. Пиннится тестом A (пиксельное сверение с независимо отрисованной строкой).
- DPI: размер призрака = row.ActualWidth/Height × dpiScale (существующий паттерн L208-209 + VisualTreeHelper.GetDpi). Тест A проверяет размеры.
- Стоимость снимка на каждое движение мыши → дёрганье при drag. Ограничение «кэш на drag» проверяется ревью кода, не юнит-тестом.
- Существующие drag-тесты (YadroPriorityDrag*, сдвиги/Cancel/Drop) должны остаться зелёными: ghost.Width/Height = размеры строки, как и сейчас → математика вставки не меняется.

---

### Task 1: Тесты точности призрака (RED)

**Files:**
- Modify: `tests/NetCat.Tests/YadroPresentationTests.cs` — 3 теста в существующем partial class. Harness уже есть: `Sta.Run`, `root`, `window.CloseTestWindow()`, `PriorityList` (SelectedIndex=2), `window.PriorityDrag`, хелперы `Row(i)`/`At(i,fraction)`, паттерн вызова `drag.Begin/Preview(force:true)` — как в `YadroPriorityDragPersistsOrderInBothDirections` (5 PriorityItem через SettingsStore(root)).

**Interfaces:**
- Consumes: существующий harness drag-тестов.
- Produces: имена тестов, на которые orientирётся Task 2 (GREEN-гейт): `Ghost_IsPixelSnapshotOfRow`, `Ghost_HasDropShadow`, `Ghost_LiftScale_IsOnePointZeroFive`.

- [ ] **Step 1: написать три падающих теста**

A `Ghost_IsPixelSnapshotOfRow`: `drag.Begin(Row(2), At(2,.5)); drag.Preview(At(2,.5), force:true);` затем восстановить `Row(2).Opacity=1` + `UpdateLayout()`, отрисовать Row(2) в ЭТАЛОННЫЙ RenderTargetBitmap (та же DPI-формула, что в проде), assert: `ghost.Source` — RenderTargetBitmap, Width/Height равны ожидаемым (row.ActualWidth/Height × dpiScale), пиксели совпадают с эталоном (CopyPixels, точное равенство или средняя abs-разница < 1). С текущей карточкой → FAIL.

B `Ghost_HasDropShadow`: тот же setup; assert `ghost.Effect is DropShadowEffect`. Сейчас Effect=null → FAIL.

C `Ghost_LiftScale_IsOnePointZeroFive`: после Begin+Preview прокачать dispatcher ~300ms; ScaleTransform из `ghost.RenderTransform` (TransformGroup); assert ScaleX ≈ 1.05 ± 0.01. Сейчас 1.035 → FAIL.

- [ ] **Step 2: запустить тесты, убедиться что падают по ожидаемым причинам**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~Ghost_"`
Expected: 3 FAIL (A: пиксели не совпадают; B: Effect null; C: 1.035 ≠ 1.05). Лог в `.superpowers/sdd/2026-12-20-dnd-polish/`.

### Task 2: Реализация снимка + тени + 1.05 (GREEN)

**Files:**
- Modify: `src/NetCat.UI/RuleDragController.cs` — блок отрисовки призрака (L180-207 → снимок), `AnimateLift` 1.035→1.05 (вызов L214 и метод L278-286 — одна константа если возможно), тень на ghost.

**Interfaces:**
- Consumes: имена тестов Task 1 (GREEN-гейт).
- Produces: ничего для других задач (самодостаточно).

- [ ] **Step 1: заменить рисование карточки на снимок строки**

`RenderTargetBitmap bmp = new((int)Math.Ceiling(w*dpiX), (int)Math.Ceiling(h*dpiY), 96*dpiX, 96*dpiY, PixelFormats.Pbgra32); bmp.Render(row); bmp.Freeze();` — по существующему DPI-паттерну файла. Кэш на drag: поле `ghostSnapshot`, берётся при первом Preview (force), очищается в Begin/Cancel — на каждое движение мыши не перерисовывать. Порядок: снимок ДО Opacity=0 исходной строки и ДО ShiftRow (текущий блок призрака уже стоит до них — сохранить порядок).

- [ ] **Step 2: тень**

`ghost.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 6, Opacity = 0.45, Direction = 270 };` — параметры моё решение (визуальную приёмку сделает пользователь в VM, Task 3).

- [ ] **Step 3: lift 1.035 → 1.05** (ambie места: вызов и цель AnimateLift).

- [ ] **Step 4: новые тесты → PASS**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~Ghost_"` → 3/3 PASS.

- [ ] **Step 5: полный Yadro-набор (регрессии нет)**

Run: `dotnet test tests/NetCat.Tests --filter "FullyQualifiedName~Yadro"`
Expected: все PASS, включая `YadroPriorityDragFlipThresholdIsSymmetric` (охрана) и существующие drag-тесты.

- [ ] **Step 6: проверить состояние на диске (без коммита)**

`git status`/`git diff --stat` — изменены только ожидаемые файлы.

### Task 3: Интегральная сборка + приёмка в VM11 (gated на Tor-агента)

- [ ] **Step 1:** дождаться отчёта Tor-агента (ses_d6f40765dffek7jMZxytTpCrBB) — не поллить; собрать его изменения.
- [ ] **Step 2:** одна общая сборка `powershell -File scripts/Build-Test.ps1 -BuildName NetCat-<интеграл>` (дефолты + DnD + Tor).
- [ ] **Step 3:** деплой в VM11 по паттерну плана дефолтов (стоп процессов → бэкап+сброс state → C:\NetCat-Test\... → task NetCatYadro → проверка лога/интернета).
- [ ] **Step 4:** визуальная приёмка пользователем: ощущение перетаскивания («переносишь над остальными»), поведение порога, дефолты («Весь трафик», тумблеры выкл).

## Self-review (выполнен)

- Spec coverage: снимок ✓ (Tasks 1-2), тень ✓, 1.05 ✓, вывод по порогу ✓ (guard-тест), VM-приёмка ✓ (Task 3).
- Step scan: каждый шаг = одно действие с проверяемым результатом.
- Type consistency: имена тестов Task 1 = GREEN-гейт Task 2; DPI/размеры согласованы с существующим кодом.
- Proportion: план соразмерен спеку (правка ~30 строк + 3 теста).