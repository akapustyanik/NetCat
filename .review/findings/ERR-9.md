<!-- пакет ERR-9 · rev-errors-tests · 2026-12-11 · completed · дословно из отчёта субагента -->

Все 19 файлов среза прочитаны, плюс проверены связанные контракты (MainViewModel, SettingsStore, UiResponsivenessMonitor, Geodata, ModuleUpdater, тесты-потребители). Отчёт ниже.

---

# Отчёт ERR-9 — UI-состояния и диалоги (rev-errors-tests)

**Прочитано полностью:** MainWindow.xaml, MainWindow.xaml.cs, EditorDialog.cs, RuleEditor.cs, FrontProxyEditor.cs, ColorPickerWindow.cs, RussianLabelConverter.cs, Theme.cs, Theme.xaml, App.xaml, ModuleProgressFill.cs, SmoothScroll.cs, ScrollSmoke.cs, StateSmoke.cs, LiveRulesSmoke.cs, HeaderSmoke.cs, TransactionSmoke.cs, AssemblyInfo.cs, GlobalUsings.cs. **Контекст (фрагменты/grep):** MainViewModel.cs (~500 строк из 2036), SettingsStore.cs:329-388, ModuleUpdater.cs:40-64/274-328, UiResponsivenessMonitor.cs, TestIsolation.cs, Candidate32UiAuditTests.cs, NovemberFrontUiTests.cs, Geodata/GeodataCache/SingBoxConfig (grep), App.xaml.cs (grep), тесты на Updater/диалоги (grep).

**Инфра-контекст подтверждён:** `DisableTestParallelization` (TestIsolation.cs:7), `IsSmoke=true` через ModuleInitializer (TestIsolation.cs:17) → ветка `!IsSmoke` в `Loaded` (MainWindow.xaml.cs:49) и `UpdatePingDisplay` (MainWindow.xaml.cs:1110) в xunit-тестах не исполняется; smoke-классы (ScrollSmoke/StateSmoke/LiveRulesSmoke/TransactionSmoke/CaptureScreensAsync) вызывает только `--smoke` через скрипты (Run-Candidate24-FullAcceptance.ps1:107-108), не `dotnet test`; `DispatcherUnhandledException`-хендлер во всём src отсутствует (grep «Unhandled» пуст) — необработанное исключение = падение приложения.

P0/P1 нет — все находки ограничены сценарием отказа или ложным зелёным.

---

## P2

**ERR-9a | P2 | UiResponsivenessMonitor.cs:23** (+ MainWindow.xaml.cs:63, MainViewModel.cs:251, SettingsStore.cs:375)
Цитата: `long start=Stopwatch.GetTimestamp();try{work();}finally{maximumAction=Math.Max(maximumAction,Stopwatch.GetElapsedTime(start).TotalMilliseconds);}`
Условия: клик по переключателю VPN/Tor/Zapret (`Vpn_Click` MainWindow.xaml.cs:63 → `Measure` без catch) → `UserRequestedVpnChange` → `UpdateDesiredState` → `Store.SaveDesiredState(next)` (MainViewModel.cs:251), а `SaveDesiredState` пишет FileStream без catch (SettingsStore.cs:375-385, только finally). Сбой диска/ACL/блокировка файла.
Что сломается: IOException уходит через Click-хендлер в dispatcher, хендлера UnhandledException нет → приложение падает. При этом тот же сбой на чекбоксе «VPN / TUN» (xaml:12, TwoWay-биндинг на `TunDesired`) проглатывается движком биндингов молча — чекбокс визуальные расходятся с DesiredState. Два разных исхода одной ошибки; остальные пути (RunAsync, MainViewModel.cs:1089) деградируют в Status — несогласованно.
Опровергнуть: FaultStore с инъекцией IOException в `SaveDesiredState` (аналог `State.Store.FailNext`, StateSmoke.cs:15) и кликом по HomeVpnSwitch в STA — ожидается падение/исключение, а не Status.

**ERR-9b | P2 | MainWindow.xaml.cs:1168** (+ 1163-1176, 1161)
Цитата: `VM.FlushDesiredState();`
Условия: `ExitAsync` — строка 1168 стоит **до** `try` (1170); `FlushDesiredState` → `SaveDesiredState` без catch (MainViewModel.cs:256-262, SettingsStore.cs:366). Сбой записи desired-state.json при выходе.
Что сломается: исключение跳过 finally-блок с `Close(); Shutdown(exitCode)` (1172-1176) → окно не закрывается; `exiting=true` уже выставлен (1167), повторный клик по X → `if (exiting) return;` (1165) → окно **навсегда** нельзя закрыть; вызов из WindowClosing — `_ = ExitAsync();` (1161) → faulted task unobserved, ни лога, ни сообщения пользователю.
Опровергнуть: тот же FaultStore, `ExitAsync()`, проверить что окно осталось и в `VM.Logs` нет записи «Завершение».

**ERR-9c | P2 | MainWindow.xaml.cs:1098** (+ MainWindow.xaml:39, 1190-1192)
Цитата: `if (!TrafficCanvas.IsVisible || TrafficCanvas.ActualWidth <= 0 || TrafficCanvas.ActualHeight <= 0) return;`
Условия: всегда — `TrafficCanvas` объявлен `Height="0" Visibility="Collapsed"` (MainWindow.xaml:39) и Visibility нигде не меняется (grep по src — только xaml:39 и чтение в cs).
Что сломается: весь код графика (1099-1106: Clear/Children/Polyline) и очередь `traffic` (32, 1095-1096) — недостижимы; `TrafficText` (1093) тоже скрыт. Smoke-проверка «Фоновый таймер рисует скрытый график…» (1192)有一半 пуста: `TrafficCanvas.Children.Count!=children` — 0==0 всегда, срабатывает только вторая дизъюнкция (тики) → ложный зелёный для графика.
Опровергнуть: grep присваиваний `TrafficCanvas.Visibility`/`Height` вне xaml — пусто; в smoke `Children.Count` до и после Hide всегда 0.

**ERR-9d | P2 | MainWindow.xaml.cs:1025** (+ 1031, 1055/1070/1074; ср. MainViewModel.cs:1096)
Цитата: `if (Interlocked.CompareExchange(ref journalActionRunning, 1, 0) != 0) return;`
Условия: двойной клик по «Повторить восстановление сети» / «Очистить ресурсы» / «Проверить физический DNS» (кнопки без IsEnabled-гейта, xaml:297) — второй клик отбрасывается **до** WriteLog begin.
Что сломается: пропущенный клик невидим в журнале (диагностическая поверхность теряет событие; для сравнения `RunTestsAsync` логирует отбрасывание: `"ZAPRET_TEST_IGNORED · test already running"`, MainViewModel.cs:1096). Плюс строка 1031: `result={(VM.Status == "Готово" ? "ok" : "failed")}` — отмена операции (`Status="Операция отменена"`, MainViewModel.cs:1088) пишется как `failed`, а ok/failed завязаны на текст статуса (заценено тестом Candidate32UiAuditTests.cs:158-160 `Assert.Equal("Готово", vm.Status)` — реформат текста пойман, но семантика «отмена=failed» нет).
Опровергнуть: RaiseEvent Click дважды подряд → насчитать `begin`-строк в `vm.Logs` (ожидается 1); отменить операцию во время работы → посмотреть `result=` в журнале.

---

## P3

**ERR-9e | P3 | MainWindow.xaml.cs:225** (+ 231, 243, 254; MainViewModel.cs:608; MainWindow.xaml:28)
Цитата: `VM.Busy = true;`
Условия: кнопки «Восстановить скрытые профили» / «Обновить выбранную сейчас» / «Удалить подписку» в диалоге «Подписки» выставляют `VM.Busy` вручную, мимо RunAsync.
Что сломается: сеттер Busy (MainViewModel.cs:608) оповещает `Idle`/`CanCancelOperation`/`CanCleanupResources`, но **не** `CanSelectOpenVpn` → ComboBox OpenVPN-профилей (`IsEnabled="{Binding CanSelectOpenVpn}"`, xaml:28) остаётся кликабельным во время операции; гейт, заложенный в xaml:28, не срабатывает. RunAsync-путь это чинит через `NotifyState()` в finally (MainViewModel.cs:1090, 1055), ручной — нет.
Опровергнуть: в STA выставить Busy=true и проверить, что `CanSelectOpenVpn` не получил PropertyChanged, а ComboBox.IsEnabled==true.

**ERR-9f | P3 | MainViewModel.cs:1086** (+ MainWindow.xaml.cs:66-67, 968; MainWindow.xaml:74, 78, 237, 54)
Цитата: `if (Busy) return; Busy = true; WorkCancellation.Dispose(); WorkCancellation = new();`
Условия: клики по «Применить правила» / «Применить сценарий» / «Применить маршрут SOCKS5» / «Сохранить настройки автопроверки» / Save_Click во время Busy — у этих кнопок нет IsEnabled-биндинга (xaml:74, 78, 237, 54, 138, 253, 295).
Что сломается: клик молча теряется — ни Status, ни лога (в отличие от RunTestsAsync и journalActionRunning). Для Apply частично смягчается авто-пайплайном (StateChanged → ScheduleRoutesApply, MainViewModel.cs:511), для Save_Click — отложенной персистентностью. Родственный случай: `Autostart_Click` при Busy молча откатывает переключатель без сообщения (MainWindow.xaml.cs:968 `if (VM.Busy) { await RefreshAutostartAsync(); return; }`).
Опровергнуть: RaiseEvent Click по Apply_Click при Busy=true → `vm.Logs` не растёт, Status не меняется.

**ERR-9g | P3 | EditorDialog.cs:18** (+ MainWindow.xaml.cs:112-120, 115; EditorDialog.cs:14)
Цитата: `Accept.Click += async (_, _) => { try { Accept.IsEnabled = false; if (OnAccept == null || await OnAccept()) DialogResult = true; } catch (Exception e) { Error.Text = NetCat.Engine.ProcessHost.Redact(e.Message); } finally { Accept.IsEnabled = true; } };`
Условия: (1) «Отмена»/Esc (`IsCancel=true`, EditorDialog.cs:14) во время await OnAccept — окно закрывается, работа продолжается; в Import_Click токен не связан с lifetime: `ReadSubscriptionAsync(source, CancellationToken.None, insecure.IsChecked == true)` (MainWindow.xaml.cs:115), а продолжение открывает PreviewImport с owner=уже закрытому диалогу (MainWindow.xaml.cs:120) и выставляет DialogResult закрытому окну. (2) `return false` (отказ пользователя, MainWindow.xaml.cs:112) не очищает `Error.Text` — старый текст ошибки остаётся висеть (ср. ShowVersionPicker, который очищает вручную: MainWindow.xaml.cs:469).
Что сломается: контракт OnAccept непредсказуем для вызывающих — «Отмена» не отменяет пайплайн импорта; устаревшая ошибка в диалоге вводит в заблуждение.
Опровергнуть: диалог с медленным OnAccept + Esc во время await → проверить, что импорт всё равно выполнился и `DialogResult`-присваивание не бросило.

**ERR-9h | P3 | StateSmoke.cs:59** (+ 64)
Цитата: `if (!store.LoadDesiredState().TunEnabled && vm.DesiredState.TunEnabled) throw new Exception("Explicit TUN intent diverged from its own store.");`
Условия: после `store.FailNext=true; check.IsChecked=false;` (StateSmoke.cs:58).
Что сломается: проверка односторонняя — ловит только расхождение «store=false, vm=true»; главный инверсный случай (store залип в true, vm=false — «намерение не дожило до диска») проходит молча. Строка 64: `try{await vm.EditProfileAsync(invalid,CancellationToken.None);throw new Exception("Invalid profile accepted");}catch(FormatException){}` — ловит **любой** FormatException внутри EditProfileAsync (в т.ч. от парсинга JSON/порта, а не валидации хоста), причина не уточняется → ложный зелёный при другой причине отказа.
Опровергнуть: подменить Store.SaveDesiredState на no-op с сохранением старого значения → дивергенция (vm=false, store=true) не даст throw.

**ERR-9i | P3 | StateSmoke.cs:44** (+ MainWindow.xaml:12)
Цитата: `var check=new CheckBox{DataContext=vm};check.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,new Binding("State.Tun"){Mode=BindingMode.TwoWay});`
Условия: StateSmoke строит синтетические контролы, а не использует реальное окно.
Что сломается: smoke проверяет биндинг на `State.Tun`, тогда как реальное окно биндит `TunDesired` (MainWindow.xaml:12, TwoWay) — сеттер TunDesired → `UserRequestedTunChange` (MainViewModel.cs:84-88) не покрыт smoke; расхождение двух целей биндинга (State.Tun vs DesiredState.TunEnabled через StateChanged, MainViewModel.cs:507-510) остаётся непроверенным.
Опровергнуть: grep StateSmoke/LiveRulesSmoke/TransactionSmoke на `TunDesired` — нигде.

**ERR-9j | P3 | LiveRulesSmoke.cs:24** (+ 39, 21)
Цитата: `if(!config.Contains(expected) || absent!=null && config.Contains(absent)) throw new InvalidOperationException("Live rules were not applied: "+vm.Status);`
Условия: проверка подстрочного вхождения в весь JSON router.json.
Что сломается: хрупко (линза б): «first.example» может совпасть с подстрокой другого значения; `.First(r=>…)` (стр. 39, 46) при отсутствии элемента даёт голое «Sequence contains no matching element» без контекста; `WaitAsync(TimeSpan.FromSeconds(15))` (стр. 21) — реальный тайминг, на медленной машине ложный TimeoutException (в отличие от `await vm.PendingRoutes` без таймаута в других местах — непоследовательно).
Опровергнуть: прогнать smoke на машине с медленным диском/CPU и watching router.json — проверить, какой именно ассерт падает первым.

**ERR-9k | P3 | TransactionSmoke.cs:62** (+ 35)
Цитата: `GC.KeepAlive(view);`
Условия: `view` создаётся на строке 35 (`CollectionViewSource.GetDefaultView(vm.Profiles)`) и больше нигде не используется до KeepAlive.
Что сломается: мёртвый код / непрозрачный инвариант — проверка CollectionChanged (стр. 37) подписана на `vm.Profiles`, не на `view`; намерение KeepAlive (удержать default view?) не документировано и, вероятно, ничего не обеспечивает (default view кэшируется самой коллекцией).
Опровергнуть: убрать строку 62 — поведение smoke не меняется.

**ERR-9l | P3 | Candidate32UiAuditTests.cs:190** (+ 203-205, 214-217, 47-50, 17)
Цитата: `public async Task JournalRetryAndStopClicksHaveExactlyOneTerminalResult()`
Условия: имя обещает «exactly one terminal result», ассерты — `Assert.Contains(vm.Logs, x => x.Contains("action=retry-network result=", StringComparison.Ordinal));` (203-205) — проверяют «≥1», не «==1».
Что сломается: (а) имя шире ассертов — двойной терминальный результат тест не поймает; (б) `JournalMarkupExposesAutomationIdsAndVisibleActionFeedback` (212-218) — grep по тексту XAML + `RoutingTests.FindRoot()` — ломается при реформате разметки и проверяет наличие строки, а не поведение биндинга; (в) STA-раннер: `dispatcher.SetResult(...)` до `Dispatcher.Run()` (47-48), исключение после SetResult → `TrySetException` (50) молча отбрасывается, InvokeAsync на мёртвом диспетчере → зависание вместо падения; (г) `Dispose(){ try { Directory.Delete(root, true); } catch { } }` (17) — пустой catch, временный каталог течёт при блокировке.
Опровергнуть: Count(...) вместо Contains для «result=» — при двойном клике тест упадёт (сейчасpassed бы).

**ERR-9m | P3 | ScrollSmoke.cs:25-26** (+ SmoothScroll.cs:32)
Цитата: `var until=DateTime.UtcNow.AddSeconds(5);` / `while(Keyboard.Modifiers!=ModifierKeys.None && DateTime.UtcNow<until) await Task.Delay(50);`
Условия: smoke ждёт отпускания модификаторов, но обработчик в smoke-режиме модификаторы игнорирует: `(!App.IsSmoke && Keyboard.Modifiers != ModifierKeys.None)` (SmoothScroll.cs:32), а ScrollSmoke достижим только при IsSmoke (MainWindow.xaml.cs:1185).
Что сломается: мёртвая логика ожидания (линза г) + реальное время (`Task.Delay(240)`, стр. 30) — хрупкий прогон; комментарий на 23-24 («do not mistake them for scrolling bugs») описывает поведение, которое в этой ветке не активно.
Опровергнуть: временно сделать IsSmoke=false в smoke-прогоне — только тогда ожидание модификаторов начнёт влиять на Handled.

**ERR-9n | P3 | MainWindow.xaml.cs:1214** (+ 1218, 1234, 1247-1253, 860-862)
Цитата: `if (VM.Strategies.Count > 2) { VM.Strategies[0].Passed = true; … }`
Условия: CaptureScreensAsync — часть проверок под的条件-гейтами.
Что сломается: (а) при ≤2 стратегиях и при `ScrollableHeight<=48` (1218) zapret-скриншот и проверка прокрутки **молча пропускаются** — smoke проходит, ничего не проверив (ложный зелёный на другой конфигурации); (б) `trayMenu.Items[2]` (1252) — жёсткий индекс в меню, построенном TrayIntegration.CreateMenu — хрупко к порядку элементов; (в) `Pages.SelectedIndex=4/2/3` захардкожены (860-862) — рассинхрон при перестановке вкладок; (г) текст «all 7 tabs» (1234) фиксирует число вкладок строкой.
Опровергнуть: прогон smoke при урезанном списке стратегий — файлы zapret-scrolled.png/scroll-check.txt не создаются, exit code 0.

**ERR-9o | P3 | MainWindow.xaml.cs:357** (+ 363; SingBoxConfig.cs:192)
Цитата: `if (route.Length == 0 && RuleValidation.Domains(s.LocalDomains).Concat(PhysicalNetwork.Capture(s.PhysicalInterface).Suffixes).Concat(["local", "lan", "home.arpa"]).Any(DomainMatch)) route = "Напрямую; DNS физического адаптера";`
Условия: «Проверить маршрут» — рукописный дубль порядка маршрутизации из SingBoxConfig.Build (линза г).
Что сломается: расхождение уже видно: в конфиге суффиксы `["local", "lan", "localdomain", "home.arpa"]` (SingBoxConfig.cs:192), в объяснении — без `localdomain` → домен «x.localdomain» получит в объяснении другой ответ, чем в фактической конфигурации. Плюс результат расчёта пишется в `d.Error.Text` (Danger-кисть, 363) и `return Task.FromResult(false)` — семантика «успех» в блоке ошибок.
Опровергнуть: объяснить «host.localdomain» — сравнить с JSON из «Показать конфигурацию».

**ERR-9p | P3 | MainWindow.xaml.cs:40**
Цитата: `responsiveness=new(Dispatcher,metrics=>VM.WriteLog($"UI_METRICS samples={metrics.Samples} maxLatencyMs={metrics.MaximumLatencyMilliseconds:0.0} p95LatencyMs={metrics.P95LatencyMilliseconds:0.0} maxActionMs={metrics.MaximumActionMilliseconds:0.0} cpuPercent={metrics.CpuPercent:0.00} {VM.UiProjectionMetrics}"));`
Условия: интерполяция без инвариантной культуры.
Что сломается: на локали с запятой-разделителем diagnostic.log получит `maxLatencyMs=12,3` — формат журнала зависит от локали машины (линза б); парсеры метрик, ожидающие точку, сломаются молча.
Опровергнуть: прогон с `CultureInfo("ru-RU")`/`de-DE` и сравнение строк UI_METRICS.

**ERR-9q | P3 | MainWindow.xaml.cs:861-862**
Цитата: `private void RoutingPage_Click(object sender,RoutedEventArgs e) => Pages.SelectedIndex=2;` / `private void ZapretPage_Click(object sender,RoutedEventArgs e) => Pages.SelectedIndex=3;`
Условия: grep по src и tests — ссылок нет ни в MainWindow.xaml, ни где-либо ещё (в xaml только ModulesPage_Click, строка 4).
Что сломается: мёртвый код — два хендлера навигации не привязаны; вероятно, Trace/упоминались в меню, которое переехало.
Опровергнуть: grep `RoutingPage_Click|ZapretPage_Click` по всему дереву — только определения.

**ERR-9r | P3 | MainWindow.xaml.cs:1075-1079**
Цитата: `backgroundTicks++;` / `UpdateTraffic(); UpdatePingDisplay(); VM.PollRuntimeState();`
Условия: TimerTick без guard/try; исключение в любом из трёх вызовов (включая цепочку PropertyChanged→сеттеры при NotifyState) уходит в dispatcher без хендлера.
Что сломается: потенциальное падение приложения раз в секунду вместо деградации; сейчас конкретных throw-путей не найдено (PollRuntimeState читает snapshot и зовёт NotifyState), поэтому P3, но это единственная незащищённая периодическая точка.
Опровергнуть:注入 throw в TrafficMonitor.CurrentSnapshot (подмена) → приложение падает на тике.

**ERR-9s | P3 | MainWindow.xaml.cs:49** (+ 59)
Цитата: `if (App.IsSmoke) return;`
Условия: все xunit-тесты получают IsSmoke=true (TestIsolation.cs:17) → ветки Loaded (обновление автостарта, ремонт подписок при ProfileFormatVersion<1) не исполняются никогда.
Что сломается: строка 59 `if (repaired) { VM.State.ProfileFormatVersion = 1; await VM.SaveAsync(); }` — единственный `await VM.SaveAsync()` в Loaded **без** try/catch (ср. 56-57, где RefreshSubscriptionAsync обёрнут) → в production-сессии сбой диска здесь уронит async-void Loaded-хендлер; в тестах ветка недостижима — покрытие нулевое.
Опровергнуть: grep тестов на `ProfileFormatVersion` в связке с MainWindow — ремонт подписок не дёргается.

**ERR-9t | P3 | MainWindow.xaml:175** (+ MainWindow.xaml.cs:711)
Цитата: `IsEnabled="{Binding Idle}"` (кнопка «Обновить выбранные») — и внутри: `if (VM.TestsBusy) throw new InvalidOperationException("Дождитесь завершения тестов или отмените их перед обновлением.");`
Условия: гейт кнопки (Idle/Busy) не совпадает с гейтом обработчика (TestsBusy).
Что сломается: во время тестов кнопка активна, клик доходит и отбивается исключением в Status — не молча, но гейт xaml врёт (линза ж): «правильный» гейт — `Idle && TestsIdle`.
Опровергнуть: запустить тест (TestsBusy=true) → button.IsEnabled==true, клик → Status содержит «Дождитесь завершения тестов».

**ERR-9u | P3 | MainWindow.xaml.cs:326**
Цитата: `load.Click += (_, _) => { var f = new OpenFileDialog { Filter = "Списки|*.lst;*.txt|Все файлы|*.*" }; if (f.ShowDialog(d) == true) text.Text = File.ReadAllText(f.FileName); };`
Условия: синхронное чтение файла в Click-хендлере без try и без ограничения размера (ср. 8 МБ-лимит в ImportFiles, строка 80).
Что сломается: залоченный/гигантский файл → необработанное исключение в Click → падение (хендлеров Unhandled нет); UI-поток блокируется на чтении.
Опровергнуть: выбрать файл без прав на чтение → ожидаемо падение/exception вместо Error.Text.

**ERR-9v | P3 | ColorPickerWindow.cs:47** (+ 63, 21)
Цитата: `swatches.Children.Add(new Border { Height = 40, CornerRadius = new(8), Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(initial)), ToolTip = "Текущий цвет" });`
Условия: `(Color)ColorConverter.ConvertFromString(initial)` — при невалидном/пустом initial возвращает null → unboxing NRE в конструкторе; вызывается из `PickColor` (MainWindow.xaml.cs:931) синхронно в Click.
Что сломается: повреждённый BaseColor/AccentColor в настройках → падение вместо открытия пикера; защита есть только на пути сохранения (AppearanceValues.Validate, MainViewModel.cs:481-482), но не на загрузке.
Опровергнуть: `new ColorPickerWindow(owner,"t","not-a-color",true)` — ожидаемо NRE.

**ERR-9w | P3 | FrontProxyEditor.cs:49** (+ 54, 67)
Цитата: `foreach (var control in new Control[] { Host, Port, Username, Password, ClearCredentials, ProcessPath, Check }) control.IsEnabled = enabled;`
Условия: во время работы Check (проверка прокси, await) пользователь переключает Mode: `Update()` (51) заново включает Check, хотя первый check ещё выполняется; второй клик → два параллельных probe.
Что сломается: гоночная запись в `Result.Text` двумя ветками и недетерминированный финальный `Check.IsEnabled = Mode.SelectedIndex is 1 or 2` (67) — состояние кнопки после серии переключений зависит от порядка завершения probe.
Опровергнуть: STA-тест: Mode 1→0→1 во время медленного CheckAsync → клик по Check проходит до первого finally.

**ERR-9y | P3 | MainWindow.xaml:54** (+ 220)
Цитата: `<TextBox Text="{Binding State.TestIntervalSeconds}" Width="65" Margin="8,0,16,0" …/>` и `<TextBox Text="{Binding State.FailureThreshold}" Width="50" …/>`
Условия: TextBox-биндинги int? по умолчанию LostFocus; нечисловой ввод → ошибка биндинга без Validation.ErrorTemplate/индикатора; у `TelegramWsPortInput` (220) — PropertyChanged, ошибка на каждыйKeystroke.
Что сломается: пользователь видит в поле «abc», а State сохраняет старое значение; «Сохранить»/«Применить порт» молча сохраняют старое (ApplyTelegramPort_Click, MainWindow.xaml.cs:1018-1022, не проверяет результат биндинга).
Опровергнуть: ввести «abc» в TestIntervalSeconds → `vm.State.TestIntervalSeconds` не изменился, видимых ошибок нет.

**ERR-9z | P3 | RuleEditor.cs:36** (+ tests-grep)
Цитата: `_ = NetCat.Engine.GeodataCache.Shared.Get(NetCat.Engine.Geodata.FilePath(window.VM.Bin, rule.Kind), rule.Kind == RuleKind.GeoIp).Match(rule.Value);`
Условия: grep тестов: `RuleEditor`, `ColorPickerWindow`, `CaptureScreensAsync` не упоминаются ни в одном xunit-файле; EditorDialog.OnAccept не raises-ится (только NovemberFrontUiTests строит EditorDialog как владельца для FrontProxyEditor; Candidate32Dev3FunctionalFixTests.cs:199 — строковый grep «new EditorDialog(» в исходнике).
Что сломается: нулевое прямое покрытие: OnAccept-контракт EditorDialog (исключение→Error, false→остаться, true→закрыться), geosite-валидация RuleEditor (35-36), пикер цветов, отрисовка ColorPicker — всё только через `--smoke`-скриншоты, которые гоняются скриптами, а не `dotnet test`. Сам `_ = Match(...)` — не потеря результата: Match бросает InvalidDataException на неизвестную категорию (Geodata.cs:32), т.е. валидация есть.
Опровергнуть: grep tests на `RuleEditor|ColorPickerWindow` — 0 совпадений.

---

## Проверено и не является находкой

- `CheckModule_Click` (MainWindow.xaml.cs:668) без RunAsync — безопасно: `CheckAllAsync` глотает все исключения по модулям, кроме OCE (ModuleUpdater.cs:310-323), а `CheckUpdatesAsync` имеет собственный гейт и catch OCE (MainViewModel.cs:1127-1138).
- `FrontProxyEditor.Check.Click` — полный try/catch/finally, включая OperationCanceledException (FrontProxyEditor.cs:65-67) — линза (з) выполнена; `Read()` бросает FormatException с человекомочитаемым текстом (73-77), который ловит EditorDialog.
- `ModuleProgressFill` — анимация только вперёд (`next>=old`), clip/pop сбалансированы, невидимый элемент скачет мгновенно (ModuleProgressFill.cs:20-31) — осознанно.
- `Theme.Apply` — порядок корректный: кисти пересоздаются до переприсваивания `HighlightBrushKey` (Theme.cs:19-30); ошибки projection-пути логируются (MainViewModel.cs:778).
- `RunAsync`/`RunTestsAsync` гlotают всё и пишут Redact-статус (MainViewModel.cs:1087-1089, 1100-1107); `StopAll_Click`, `CleanupResources_Click`, `OpenDiagnosticLog_Click`, `OpenModuleGitHub_Click` имеют собственные try/catch с Redact и записью в журнал.
- `EditorDialog.Advanced`/`Insert` корректно оставляют Error последним ребёнком (EditorDialog.cs:23-29).
- `m.Check.Release!` в InstallModule_Click (730) безопасен: `CanSelectUpdate ⇒ Available ⇒ Release != null` (ModuleUpdater.cs:53-56).

---

## Не прочитано (назначено, но не осмотрено)

- **MainViewModel.cs** — ~1500 строк из 2036 (прочитаны фрагменты 80-159, 245-289, 474-571, 595-639, 770-829, 990-1169, 1870-1914): CommitDraftAsync целиком, PendingSelection/selectionRevision-пайплайн (146-244), SaveTor/StartTor/FetchTorBridges, NotifyTorState, Dispose, автоматический апдейт-проводка.
- **App.xaml.cs** — только grep (Unhandled/IsSmoke/CaptureScreens/Shutdown); тело OnStartup (14-303) не читалось (зона SEC-4).
- **SettingsStore.cs** — только 329-388 (Load/SaveDesiredState); остальное — SEC-1.
- **ModuleUpdater.cs** — фрагменты 40-64, 274-328; **Geodata.cs/GeodataCache.cs/SingBoxConfig.cs** — только grep-выжимки; **TouchpadScrollTests.cs** — только grep (формула WheelScrollLines продублирована в тесте, строки 262/284 — возможная тавтология, зона ERR-7).
- Файлы UI вне среза, читавшиеся опосредованно: ProcessPickerWindow, WindowFrame, UiProjection, WindowManager, WindowPresentationSession, TrayIconService, TrayIntegration, JournalActionFeedback, HeaderSmoke-зависимый ShellHandoff — не открывались (CONC-2/SEC-4).
- **Candidate32UiAuditTests.Sta-раннер** — прочитан, но фактическое поведение при падении после SetResult (зависание vs TrySetException) не эмулировалось — вывод по строкам 47-50, не по прогону.
- Smoke-классы в живом прогоне не запускались (правило: приложение/бинарники не запускать) — все выводы о них статические.