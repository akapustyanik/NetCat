# STAGE 3 — MERGE (рабочий файл: вердикты cite-check × находки)

Дата: 2026-12-11 · HEAD b435190f · всего находок: 530 · цитат-вердиктов: 530/530 (4 батча cite-check)

## Правила
- Dиск — истина; номера строк субагентов систематически редужены: **grep по тексту цитаты, не доверять номерам**. Сдвиги: MainViewModel +9 (≥~1450), TorService +8, Beta1RuntimeTests +2, PhysicalNetworkMonitor +7, ModuleUpdater +8, SubscriptionClient ±3; MainWindow.xaml.cs без сдвига.
- FALSE отсеиваются до merge. FIX — номер исправлен скептиком (указан в строке). СУЖЕНА — суть claim сужена (указано).
- FALSE PROBE-d в отчёте CONC+NET = находка CONC-2b-d (Program.cs LifetimeProbe); при merge пакет CONC-2b-* → PROBE-*.
- Коллизия ID: находка ERR-8b (в файле ERR-8.md) ≠ пакет ERR-8b (ERR-8b-a..o) — при слиянии находку ERR-8b переименовать в PROBE-b… нет: REALAPP-b (в queue принято «переименовать» — здесь закреплено имя REALAPP-b).
- Пакет CONC-2b → PROBE (PROBE-a..e). ID-пропуск ERR-9x — находки нет.

## Вердикты по пакетам
- CONC-1 = 7
- CONC-2 = 11
- CONC-2b = 5
- CONC-3 = 5
- CONC-4 = 12
- CONC-5 = 9
- CONC-6 = 12
- ERR-1 = 25
- ERR-10 = 34
- ERR-11 = 17
- ERR-2 = 16
- ERR-3 = 24
- ERR-4 = 26
- ERR-5 = 30
- ERR-6 = 23
- ERR-7 = 30
- ERR-8 = 25
- ERR-8b = 15
- ERR-9 = 25
- NET-1 = 16
- NET-2 = 4
- NET-3 = 7
- NET-4 = 7
- NET-5 = 10
- NET-6 = 18
- SEC-1 = 10
- SEC-2 = 9
- SEC-3 = 10
- SEC-4 = 9
- SEC-5 = 10
- SEC-6 = 7
- SEC-7 = 4
- UPD-1 = 12
- UPD-2 = 13
- UPD-3 = 7
- UPD-4 = 26

## FALSE (отсеяны, 30)
- ERR-2a
- ERR-2b
- ERR-2c
- ERR-2d
- ERR-2e
- ERR-2f
- ERR-2g
- ERR-2h
- ERR-2i
- ERR-2j
- ERR-2k
- ERR-2l
- ERR-2m
- ERR-2n
- ERR-2o
- ERR-2p
- ERR-3v
- ERR-3x
- SEC-2h
- SEC-3a
- SEC-5h
- SEC-5j
- SEC-6c
- SEC-6e
- SEC-6g
- SEC-7c
- SEC-7d
- UPD-2b
- UPD-4d
- UPD-4v

## UNCLEAR (2 — на judge при необходимости)
- SEC-3e
- UPD-4j

## Cite-FIX (substance TRUE, номера исправлены — 19)
- ERR-1v: частичных классов 24, не 25 (substance держится)
- NET-6a: Models.cs :155→:156
- UPD-3e: MainViewModel :2033-2034→:2042-2043
- SEC-7a: TorService :586→:594, :590-591→:598-599; MainViewModel :1814/1818→:1823/:1827
- NET-5g: TorService :617-624→:625-632 (+8)
- CONC-4d: MainViewModel :1808/:1814/:1817-1818→:1817/:1823/:1826-1827 (+9)
- UPD-3c: MainViewModel :1835→:1844
- NET-5b: TorService :524→:532, :660-666→:668-674, L526-529→:536 (+8)
- SEC-5i: Beta1RuntimeTests :100/106→:102/:108
- UPD-3a: MainViewModel :1978→:1987
- ERR-3j: :134→:157 (off-by-23>±3, substance TRUE)
- NET-5h: TorService :537→:545 (+8)
- NET-1b: MainViewModel :1526→:1535 (+9-регион)
- SEC-5e: MainViewModel :1812→:1821
- UPD-4b: ModuleUpdater :950-974→:958-982 (+8 сдвиг — второе подтверждение)
- NET-5a: TorService :464-466→:472-474, :898-902→:906-910 (+8)
- NET-3e: RuntimeCoordinator :1566→:1568
- SEC-5f: TorService :518→:526
- CONC-2f: MainViewModel :1825→:1834 (+9, не uniform)

## СУЖЕНЫ (TRUE, суть сужена — 12)
- UPD-2h: латентность/учёт; global.json НА ДИСКЕ vs coverage «удалён» — расхождение учёта
- SEC-2c: ядро — `""` в AllowedExtensions обнуляет проверку файлов без расширения :155; AllowedExtensionlessFiles мёртв; НЕ fail-open Count==0 — латентен
- NET-5f: сужена: остаётся ветка «секундный GETINFO» (:448-458); ветка «teardown поколения» опровергнута guard'ом :455-456
- UPD-2k: латентность/учёт
- ERR-3h: премисса опровергнута: ProjectReference ReferenceOutputAssembly="false" НЕ исключает сборку проекта; остаётся хрупкость layout-пути bin/<cfg>/net8.0-windows
- UPD-2l: латентность/учёт
- SEC-7a: реальный путь — faulted-задача мимо фильтров :83/:116 → GetResult бросает внутри lock(stateGate), а не «drain завис >15 с»
- UPD-2f: латентность/учёт
- UPD-2g: латентность/учёт
- SEC-4i: формальный CA5392
- UPD-2a: сужена: Build-Release→Build-Test без подписи :15 → Pack-Portable :12 → sign-ветка ReleaseTool БЕЗ проверки Authenticode :65-110 → «Signed assets prepared» :13; Sign-Release никем не зван (grep); ручной порядок RELEASE_GUIDE.md:55 — документированный фикс
- UPD-2m: латентность/учёт

## Merge-группы (подтверждены кодом — слить в одну запись)
- **M1 App.xaml.cs:205** _ = vm.SetTelegramEnabledAsync(...) unobserved: CONC-2a + CONC-3c + CONC-4l (сверено кодом: App.xaml.cs:205 дословно; JUDGE исправил состав — CONC-1a (ProcessHost.cs:190-193 гонка readers) и CONC-3a (реентрантный ExitAsync) к :205 НЕ относятся, выведены; CONC-3a сливается с CONC-3b/UPD-3c отдельной группой; аспект CONC-3c — устаревший снимок Telegram.Running — сохранить подпунктом слитой записи под ID CONC-2a; sibling CONC-4b — связанный пункт темы telegram (+NET-6a)).
- **M2** CONC-5a (+ CONC-3d) — подтверждено.
- **M3** CONC-4d + CONC-5b — подтверждено.
- **M4** NET-3c + NET-5c + NET-5d — подтверждено.
- **M5** NET-3g + NET-5e — подтверждено (замечание Claude снято, substance TRUE).
- **M6** NET-1i + NET-4j — подтверждено.
- **M7** NET-5i + NET-5c + NET-4k — подтверждено (cite-FIX NET-5i).
- **M8** SEC-1j + SEC-1k — подтверждено.
- **M9 UPD-4** UPD-4b + UPD-4c + UPD-4k + UPD-4l + UPD-4o (CONC-6k FALSE → остаётся UPD-4b; cite-FIX :958-982).
- Прочие заготовки queue «Этап 3 — заготовки» (текст-вместо-поведения ×25; дубли хелперов; гигиена фикстур; тайминги; silent skip; локальные копии production-логики; русские presentation-строки) — сворачивать в темы при подготовке REPORT, FALSE-участники уже отсеяны.

## Находки по пакетам (verdict × id × файл)

### CONC-1
- CONC-1a | P2 | CONC-1:3 | TRUE [MERGE]
- CONC-1b | P3 | CONC-1:17 | TRUE
- CONC-1c | P3 | CONC-1:32 | TRUE
- CONC-1d | P3 | CONC-1:43 | TRUE
- CONC-1e | P3 | CONC-1:57 | TRUE
- CONC-1f | P3 | CONC-1:72 | TRUE
- CONC-1g | P3 | CONC-1:86 | TRUE

### CONC-2
- CONC-2a | P2 | CONC-2:13 | TRUE [MERGE]
- CONC-2b | P2 | CONC-2:25 | TRUE
- CONC-2c | P2 | CONC-2:37 | TRUE
- CONC-2d | P3 | CONC-2:49 | TRUE
- CONC-2e | P3 | CONC-2:61 | TRUE
- CONC-2f | P3 | CONC-2:73 | TRUE [FIX]
- CONC-2g | P3 | CONC-2:85 | TRUE
- CONC-2h | P3 | CONC-2:97 | TRUE
- CONC-2i | P3 | CONC-2:109 | TRUE
- CONC-2j | P3 | CONC-2:121 | TRUE
- CONC-2k | P3 | CONC-2:133 | TRUE

### CONC-2b
- CONC-2b-a | P3 | CONC-2b:20 | TRUE
- CONC-2b-b | P3 | CONC-2b:34 | TRUE
- CONC-2b-c | P3 | CONC-2b:47 | TRUE
- CONC-2b-d | P3 | CONC-2b:62 | TRUE
- CONC-2b-e | P3 | CONC-2b:80 | TRUE

### CONC-3
- CONC-3a | P2 | CONC-3:9 | TRUE [MERGE]
- CONC-3b | P3 | CONC-3:25 | TRUE
- CONC-3c | P3 | CONC-3:38 | TRUE [MERGE]
- CONC-3d | P3 | CONC-3:52 | TRUE [MERGE]
- CONC-3e | P3 | CONC-3:64 | TRUE

### CONC-4
- CONC-4a | P2 | CONC-4:9 | TRUE
- CONC-4b | P3 | CONC-4:32 | TRUE
- CONC-4c | P3 | CONC-4:51 | TRUE
- CONC-4d | P3 | CONC-4:69 | TRUE [FIX,MERGE]
- CONC-4e | P3 | CONC-4:88 | TRUE
- CONC-4f | P3 | CONC-4:106 | TRUE
- CONC-4g | P3 | CONC-4:120 | TRUE
- CONC-4h | P3 | CONC-4:138 | TRUE
- CONC-4i | P3 | CONC-4:156 | TRUE
- CONC-4j | P3 | CONC-4:172 | TRUE
- CONC-4k | P3 | CONC-4:184 | TRUE
- CONC-4l | P3 | CONC-4:200 | TRUE [MERGE]

### CONC-5
- CONC-5a | P2 | CONC-5:11 | TRUE [MERGE]
- CONC-5b | P3 | CONC-5:26 | TRUE [MERGE]
- CONC-5c | P3 | CONC-5:40 | TRUE
- CONC-5d | P3 | CONC-5:55 | TRUE
- CONC-5e | P3 | CONC-5:69 | TRUE
- CONC-5f | P3 | CONC-5:83 | TRUE
- CONC-5g | P3 | CONC-5:98 | TRUE
- CONC-5h | P3 | CONC-5:113 | TRUE
- CONC-5i | P3 | CONC-5:127 | TRUE

### CONC-6
- CONC-6a | P2 | CONC-6:9 | TRUE
- CONC-6b | P2 | CONC-6:23 | TRUE
- CONC-6c | P3 | CONC-6:39 | TRUE
- CONC-6d | P3 | CONC-6:55 | TRUE
- CONC-6e | P3 | CONC-6:70 | TRUE
- CONC-6f | P3 | CONC-6:84 | TRUE
- CONC-6g | P3 | CONC-6:96 | TRUE
- CONC-6h | P3 | CONC-6:114 | TRUE
- CONC-6i | P3 | CONC-6:129 | TRUE
- CONC-6j | P3 | CONC-6:142 | TRUE
- CONC-6k | P3 | CONC-6:154 | TRUE
- CONC-6l | P3 | CONC-6:166 | TRUE

### ERR-1
- ERR-1a | P2 | ERR-1:13 | TRUE
- ERR-1b | P2 | ERR-1:19 | TRUE
- ERR-1c | P2 | ERR-1:25 | TRUE
- ERR-1d | P2 | ERR-1:31 | TRUE
- ERR-1e | P2 | ERR-1:37 | TRUE
- ERR-1f | P2 | ERR-1:43 | TRUE
- ERR-1g | P2 | ERR-1:49 | TRUE
- ERR-1h | P2 | ERR-1:55 | TRUE
- ERR-1i | P2 | ERR-1:61 | TRUE
- ERR-1j | P2 | ERR-1:67 | TRUE
- ERR-1k | P3 | ERR-1:77 | TRUE
- ERR-1l | P3 | ERR-1:83 | TRUE
- ERR-1m | P3 | ERR-1:89 | TRUE
- ERR-1n | P3 | ERR-1:95 | TRUE
- ERR-1o | P3 | ERR-1:101 | TRUE
- ERR-1p | P3 | ERR-1:107 | TRUE
- ERR-1q | P3 | ERR-1:113 | TRUE
- ERR-1r | P3 | ERR-1:119 | TRUE
- ERR-1s | P3 | ERR-1:125 | TRUE
- ERR-1t | P3 | ERR-1:131 | TRUE
- ERR-1u | P3 | ERR-1:137 | TRUE
- ERR-1v | P3 | ERR-1:143 | TRUE [FIX]
- ERR-1w | P3 | ERR-1:149 | TRUE
- ERR-1x | P3 | ERR-1:155 | TRUE
- ERR-1y | P3 | ERR-1:165 | TRUE

### ERR-10
- ERR-10a | P2 | ERR-10:21 | TRUE
- ERR-10b | P2 | ERR-10:26 | TRUE
- ERR-10c | P2 | ERR-10:31 | TRUE
- ERR-10d | P2 | ERR-10:36 | TRUE
- ERR-10e | P2 | ERR-10:41 | TRUE
- ERR-10f | P2 | ERR-10:46 | TRUE
- ERR-10g | P2 | ERR-10:51 | TRUE
- ERR-10h | P3 | ERR-10:58 | TRUE
- ERR-10i | P3 | ERR-10:63 | TRUE
- ERR-10j | P3 | ERR-10:68 | TRUE
- ERR-10k | P3 | ERR-10:73 | TRUE
- ERR-10l | P3 | ERR-10:78 | TRUE
- ERR-10m | P3 | ERR-10:83 | TRUE
- ERR-10n | P3 | ERR-10:88 | TRUE
- ERR-10o | P3 | ERR-10:93 | TRUE
- ERR-10p | P3 | ERR-10:98 | TRUE
- ERR-10q | P3 | ERR-10:103 | TRUE
- ERR-10r | P3 | ERR-10:108 | TRUE
- ERR-10s | P3 | ERR-10:113 | TRUE
- ERR-10t | P3 | ERR-10:118 | TRUE
- ERR-10u | P3 | ERR-10:123 | TRUE
- ERR-10v | P3 | ERR-10:128 | TRUE
- ERR-10w | P3 | ERR-10:133 | TRUE
- ERR-10x | P3 | ERR-10:138 | TRUE
- ERR-10y | P3 | ERR-10:143 | TRUE
- ERR-10z | P3 | ERR-10:148 | TRUE
- ERR-10aa | P3 | ERR-10:153 | TRUE
- ERR-10ab | P3 | ERR-10:158 | TRUE
- ERR-10ac | P3 | ERR-10:163 | TRUE
- ERR-10ad | P3 | ERR-10:168 | TRUE
- ERR-10ae | P3 | ERR-10:175 | TRUE
- ERR-10af | P3 | ERR-10:179 | TRUE
- ERR-10ag | P3 | ERR-10:183 | TRUE
- ERR-10ah | P3 | ERR-10:187 | TRUE

### ERR-11
- ERR-11a | P1 | ERR-11:15 | TRUE
- ERR-11b | P2 | ERR-11:21 | TRUE
- ERR-11c | P2 | ERR-11:27 | TRUE
- ERR-11d | P2 | ERR-11:33 | TRUE
- ERR-11e | P2 | ERR-11:39 | TRUE
- ERR-11f | P2 | ERR-11:45 | TRUE
- ERR-11g | P2 | ERR-11:54 | TRUE
- ERR-11h | P2 | ERR-11:60 | TRUE
- ERR-11i | P3 | ERR-11:66 | TRUE
- ERR-11j | P3 | ERR-11:72 | TRUE
- ERR-11k | P3 | ERR-11:81 | TRUE
- ERR-11l | P3 | ERR-11:88 | TRUE
- ERR-11m | P3 | ERR-11:96 | TRUE
- ERR-11n | P3 | ERR-11:103 | TRUE
- ERR-11o | P3 | ERR-11:109 | TRUE
- ERR-11p | P3 | ERR-11:115 | TRUE
- ERR-11q | P3 | ERR-11:121 | TRUE

### ERR-2
- ERR-2a | P1 | ERR-2:14 | FALSE
- ERR-2b | P1 | ERR-2:41 | FALSE
- ERR-2c | P1 | ERR-2:58 | FALSE
- ERR-2d | P2 | ERR-2:79 | FALSE
- ERR-2e | P2 | ERR-2:100 | FALSE
- ERR-2f | P2 | ERR-2:118 | FALSE
- ERR-2g | P2 | ERR-2:138 | FALSE
- ERR-2h | P2 | ERR-2:159 | FALSE
- ERR-2i | P3 | ERR-2:177 | FALSE
- ERR-2j | P3 | ERR-2:203 | FALSE
- ERR-2k | P3 | ERR-2:227 | FALSE
- ERR-2l | P3 | ERR-2:250 | FALSE
- ERR-2m | P3 | ERR-2:269 | FALSE
- ERR-2n | P3 | ERR-2:289 | FALSE
- ERR-2o | P3 | ERR-2:311 | FALSE
- ERR-2p | P3 | ERR-2:331 | FALSE

### ERR-3
- ERR-3a | P2 | ERR-3:13 | TRUE
- ERR-3b | P2 | ERR-3:27 | TRUE
- ERR-3c | P2 | ERR-3:38 | TRUE
- ERR-3d | P2 | ERR-3:55 | TRUE
- ERR-3e | P2 | ERR-3:70 | TRUE
- ERR-3f | P2 | ERR-3:87 | TRUE
- ERR-3g | P2 | ERR-3:96 | TRUE
- ERR-3h | P2 | ERR-3:106 | TRUE [СУЖЕНА]
- ERR-3i | P2 | ERR-3:117 | TRUE
- ERR-3j | P3 | ERR-3:135 | TRUE [FIX]
- ERR-3k | P3 | ERR-3:143 | TRUE
- ERR-3l | P3 | ERR-3:152 | TRUE
- ERR-3m | P3 | ERR-3:160 | TRUE
- ERR-3n | P3 | ERR-3:169 | TRUE
- ERR-3o | P3 | ERR-3:184 | TRUE
- ERR-3p | P3 | ERR-3:197 | TRUE
- ERR-3q | P3 | ERR-3:206 | TRUE
- ERR-3r | P3 | ERR-3:214 | TRUE
- ERR-3s | P3 | ERR-3:224 | TRUE
- ERR-3t | P3 | ERR-3:236 | TRUE
- ERR-3u | P3 | ERR-3:244 | TRUE
- ERR-3v | P3 | ERR-3:255 | FALSE
- ERR-3w | P3 | ERR-3:263 | TRUE
- ERR-3x | P3 | ERR-3:273 | FALSE

### ERR-4
- ERR-4a | P2 | ERR-4:16 | TRUE
- ERR-4b | P2 | ERR-4:31 | TRUE
- ERR-4c | P2 | ERR-4:43 | TRUE
- ERR-4d | P2 | ERR-4:53 | TRUE
- ERR-4e | P2 | ERR-4:61 | TRUE
- ERR-4f | P2 | ERR-4:80 | TRUE
- ERR-4g | P2 | ERR-4:95 | TRUE
- ERR-4h | P2 | ERR-4:102 | TRUE
- ERR-4i | P2 | ERR-4:111 | TRUE
- ERR-4j | P2 | ERR-4:120 | TRUE
- ERR-4k | P2 | ERR-4:136 | TRUE
- ERR-4l | P2 | ERR-4:150 | TRUE
- ERR-4m | P3 | ERR-4:160 | TRUE
- ERR-4n | P3 | ERR-4:167 | TRUE
- ERR-4o | P3 | ERR-4:173 | TRUE
- ERR-4p | P3 | ERR-4:180 | TRUE
- ERR-4q | P3 | ERR-4:189 | TRUE
- ERR-4r | P3 | ERR-4:196 | TRUE
- ERR-4s | P3 | ERR-4:202 | TRUE
- ERR-4t | P3 | ERR-4:208 | TRUE
- ERR-4u | P3 | ERR-4:215 | TRUE
- ERR-4v | P3 | ERR-4:221 | TRUE
- ERR-4w | P3 | ERR-4:229 | TRUE
- ERR-4x | P3 | ERR-4:235 | TRUE
- ERR-4y | P3 | ERR-4:241 | TRUE
- ERR-4z | P3 | ERR-4:251 | TRUE

### ERR-5
- ERR-5a | P2 | ERR-5:11 | TRUE
- ERR-5b | P2 | ERR-5:18 | TRUE
- ERR-5c | P2 | ERR-5:24 | TRUE
- ERR-5d | P3 | ERR-5:33 | TRUE
- ERR-5e | P3 | ERR-5:39 | TRUE
- ERR-5f | P3 | ERR-5:45 | TRUE
- ERR-5g | P3 | ERR-5:51 | TRUE
- ERR-5h | P3 | ERR-5:57 | TRUE
- ERR-5i | P3 | ERR-5:64 | TRUE
- ERR-5j | P3 | ERR-5:70 | TRUE
- ERR-5k | P3 | ERR-5:76 | TRUE
- ERR-5l | P3 | ERR-5:82 | TRUE
- ERR-5m | P3 | ERR-5:89 | TRUE
- ERR-5n | P3 | ERR-5:95 | TRUE
- ERR-5o | P3 | ERR-5:101 | TRUE
- ERR-5p | P3 | ERR-5:107 | TRUE
- ERR-5q | P3 | ERR-5:113 | TRUE
- ERR-5r | P3 | ERR-5:119 | TRUE
- ERR-5s | P3 | ERR-5:125 | TRUE
- ERR-5t | P3 | ERR-5:131 | TRUE
- ERR-5u | P3 | ERR-5:137 | TRUE
- ERR-5v | P3 | ERR-5:144 | TRUE
- ERR-5w | P3 | ERR-5:150 | TRUE
- ERR-5x | P3 | ERR-5:156 | TRUE
- ERR-5y | P3 | ERR-5:162 | TRUE
- ERR-5z | P3 | ERR-5:169 | TRUE
- ERR-5aa | P3 | ERR-5:175 | TRUE
- ERR-5ab | P3 | ERR-5:181 | TRUE
- ERR-5ac | P3 | ERR-5:187 | TRUE
- ERR-5ad | P3 | ERR-5:193 | TRUE

### ERR-6
- ERR-6a | P2 | ERR-6:22 | TRUE
- ERR-6b | P2 | ERR-6:31 | TRUE
- ERR-6c | P2 | ERR-6:41 | TRUE
- ERR-6d | P2 | ERR-6:50 | TRUE
- ERR-6e | P2 | ERR-6:59 | TRUE
- ERR-6f | P2 | ERR-6:68 | TRUE
- ERR-6g | P3 | ERR-6:78 | TRUE
- ERR-6h | P3 | ERR-6:87 | TRUE
- ERR-6i | P3 | ERR-6:96 | TRUE
- ERR-6j | P3 | ERR-6:105 | TRUE
- ERR-6k | P3 | ERR-6:114 | TRUE
- ERR-6l | P3 | ERR-6:123 | TRUE
- ERR-6m | P3 | ERR-6:132 | TRUE
- ERR-6n | P3 | ERR-6:142 | TRUE
- ERR-6o | P3 | ERR-6:151 | TRUE
- ERR-6p | P3 | ERR-6:167 | TRUE
- ERR-6q | P3 | ERR-6:190 | TRUE
- ERR-6r | P3 | ERR-6:199 | TRUE
- ERR-6s | P3 | ERR-6:208 | TRUE
- ERR-6t | P3 | ERR-6:217 | TRUE
- ERR-6u | P3 | ERR-6:231 | TRUE
- ERR-6v | P3 | ERR-6:242 | TRUE
- ERR-6w | P3 | ERR-6:252 | TRUE

### ERR-7
- ERR-7a | P2 | ERR-7:11 | TRUE
- ERR-7b | P2 | ERR-7:20 | TRUE
- ERR-7c | P2 | ERR-7:31 | TRUE
- ERR-7d | P2 | ERR-7:40 | TRUE
- ERR-7e | P2 | ERR-7:54 | TRUE
- ERR-7f | P3 | ERR-7:64 | TRUE
- ERR-7g | P3 | ERR-7:70 | TRUE
- ERR-7h | P3 | ERR-7:79 | TRUE
- ERR-7i | P3 | ERR-7:89 | TRUE
- ERR-7j | P3 | ERR-7:97 | TRUE
- ERR-7k | P3 | ERR-7:107 | TRUE
- ERR-7l | P3 | ERR-7:118 | TRUE
- ERR-7m | P3 | ERR-7:126 | TRUE
- ERR-7n | P3 | ERR-7:135 | TRUE
- ERR-7o | P3 | ERR-7:138 | TRUE
- ERR-7p | P3 | ERR-7:147 | TRUE
- ERR-7q | P3 | ERR-7:156 | TRUE
- ERR-7r | P3 | ERR-7:165 | TRUE
- ERR-7s | P3 | ERR-7:173 | TRUE
- ERR-7t | P3 | ERR-7:186 | TRUE
- ERR-7u | P3 | ERR-7:193 | TRUE
- ERR-7v | P3 | ERR-7:200 | TRUE
- ERR-7w | P3 | ERR-7:210 | TRUE
- ERR-7x | P3 | ERR-7:217 | TRUE
- ERR-7y | P3 | ERR-7:223 | TRUE
- ERR-7z | P3 | ERR-7:229 | TRUE
- ERR-7aa | P3 | ERR-7:238 | TRUE
- ERR-7bb | P3 | ERR-7:246 | TRUE
- ERR-7cc | P3 | ERR-7:252 | TRUE
- ERR-7ad | P3 | ERR-7:261 | TRUE

### ERR-8
- ERR-8a | P2 | ERR-8:13 | TRUE
- ERR-8b | P2 | ERR-8:21 | TRUE
- ERR-8c | P3 | ERR-8:30 | TRUE
- ERR-8d | P3 | ERR-8:39 | TRUE
- ERR-8e | P3 | ERR-8:47 | TRUE
- ERR-8f | P3 | ERR-8:56 | TRUE
- ERR-8g | P3 | ERR-8:64 | TRUE
- ERR-8h | P3 | ERR-8:72 | TRUE
- ERR-8i | P3 | ERR-8:80 | TRUE
- ERR-8j | P3 | ERR-8:88 | TRUE
- ERR-8k | P3 | ERR-8:96 | TRUE
- ERR-8l | P3 | ERR-8:104 | TRUE
- ERR-8m | P3 | ERR-8:117 | TRUE
- ERR-8n | P3 | ERR-8:125 | TRUE
- ERR-8o | P3 | ERR-8:133 | TRUE
- ERR-8p | P3 | ERR-8:143 | TRUE
- ERR-8q | P3 | ERR-8:152 | TRUE
- ERR-8r | P3 | ERR-8:160 | TRUE
- ERR-8s | P3 | ERR-8:168 | TRUE
- ERR-8t | P3 | ERR-8:176 | TRUE
- ERR-8u | P3 | ERR-8:184 | TRUE
- ERR-8v | P3 | ERR-8:192 | TRUE
- ERR-8w | P3 | ERR-8:200 | TRUE
- ERR-8x | P3 | ERR-8:209 | TRUE
- ERR-8y | P3 | ERR-8:217 | TRUE

### ERR-8b
- ERR-8b-a | P2 | ERR-8b:13 | TRUE
- ERR-8b-b | P2 | ERR-8b:45 | TRUE
- ERR-8b-c | P2 | ERR-8b:61 | TRUE
- ERR-8b-d | P3 | ERR-8b:82 | TRUE
- ERR-8b-e | P3 | ERR-8b:106 | TRUE
- ERR-8b-f | P3 | ERR-8b:123 | TRUE
- ERR-8b-g | P3 | ERR-8b:145 | TRUE
- ERR-8b-h | P3 | ERR-8b:163 | TRUE
- ERR-8b-i | P3 | ERR-8b:187 | TRUE
- ERR-8b-j | P3 | ERR-8b:213 | TRUE
- ERR-8b-k | P3 | ERR-8b:236 | TRUE
- ERR-8b-l | P3 | ERR-8b:258 | TRUE
- ERR-8b-m | P3 | ERR-8b:275 | TRUE
- ERR-8b-n | P3 | ERR-8b:295 | TRUE
- ERR-8b-o | P3 | ERR-8b:313 | TRUE

### ERR-9
- ERR-9a | P2 | ERR-9:19 | TRUE
- ERR-9b | P2 | ERR-9:25 | TRUE
- ERR-9c | P2 | ERR-9:31 | TRUE
- ERR-9d | P2 | ERR-9:37 | TRUE
- ERR-9e | P3 | ERR-9:47 | TRUE
- ERR-9f | P3 | ERR-9:53 | TRUE
- ERR-9g | P3 | ERR-9:59 | TRUE
- ERR-9h | P3 | ERR-9:65 | TRUE
- ERR-9i | P3 | ERR-9:71 | TRUE
- ERR-9j | P3 | ERR-9:77 | TRUE
- ERR-9k | P3 | ERR-9:83 | TRUE
- ERR-9l | P3 | ERR-9:89 | TRUE
- ERR-9m | P3 | ERR-9:95 | TRUE
- ERR-9n | P3 | ERR-9:101 | TRUE
- ERR-9o | P3 | ERR-9:107 | TRUE
- ERR-9p | P3 | ERR-9:113 | TRUE
- ERR-9q | P3 | ERR-9:119 | TRUE
- ERR-9r | P3 | ERR-9:125 | TRUE
- ERR-9s | P3 | ERR-9:131 | TRUE
- ERR-9t | P3 | ERR-9:137 | TRUE
- ERR-9u | P3 | ERR-9:143 | TRUE
- ERR-9v | P3 | ERR-9:149 | TRUE
- ERR-9w | P3 | ERR-9:155 | TRUE
- ERR-9y | P3 | ERR-9:161 | TRUE
- ERR-9z | P3 | ERR-9:167 | TRUE

### NET-1
- NET-1a | P2 | NET-1:9 | TRUE
- NET-1b | P2 | NET-1:23 | TRUE [FIX]
- NET-1c | P2 | NET-1:36 | TRUE
- NET-1d | P3 | NET-1:48 | TRUE
- NET-1e | P3 | NET-1:62 | TRUE
- NET-1f | P3 | NET-1:73 | TRUE
- NET-1g | P3 | NET-1:81 | TRUE
- NET-1h | P3 | NET-1:90 | TRUE
- NET-1i | P3 | NET-1:103 | TRUE [MERGE]
- NET-1j | P3 | NET-1:118 | TRUE
- NET-1k | P3 | NET-1:126 | TRUE
- NET-1l | P3 | NET-1:134 | TRUE
- NET-1m | P3 | NET-1:150 | TRUE
- NET-1n | P3 | NET-1:158 | TRUE
- NET-1o | P3 | NET-1:173 | TRUE
- NET-1p | P3 | NET-1:184 | TRUE

### NET-2
- NET-2a | P2 | NET-2:11 | TRUE
- NET-2b | P2 | NET-2:51 | TRUE
- NET-2c | P3 | NET-2:101 | TRUE
- NET-2d | P3 | NET-2:147 | TRUE

### NET-3
- NET-3a | P2 | NET-3:9 | TRUE
- NET-3b | P3 | NET-3:54 | TRUE
- NET-3c | P3 | NET-3:74 | TRUE [MERGE]
- NET-3d | P3 | NET-3:105 | TRUE
- NET-3e | P3 | NET-3:135 | TRUE [FIX]
- NET-3f | P3 | NET-3:160 | TRUE
- NET-3g | P3 | NET-3:187 | TRUE [MERGE]

### NET-4
- NET-4a | P2 | NET-4:9 | TRUE
- NET-4b | P2 | NET-4:49 | TRUE
- NET-4c | P3 | NET-4:101 | TRUE
- NET-4d | P3 | NET-4:126 | TRUE
- NET-4e | P3 | NET-4:146 | TRUE
- NET-4f | P3 | NET-4:170 | TRUE
- NET-4g | P3 | NET-4:198 | TRUE

### NET-5
- NET-5a | P2 | NET-5:13 | TRUE [FIX]
- NET-5b | P2 | NET-5:44 | TRUE [FIX]
- NET-5c | P3 | NET-5:71 | TRUE [MERGE]
- NET-5d | P3 | NET-5:93 | TRUE [MERGE]
- NET-5e | P3 | NET-5:117 | TRUE [MERGE]
- NET-5f | P3 | NET-5:138 | TRUE [СУЖЕНА]
- NET-5g | P3 | NET-5:156 | TRUE [FIX]
- NET-5h | P3 | NET-5:177 | TRUE [FIX]
- NET-5i | P3 | NET-5:194 | TRUE [MERGE]
- NET-5j | P3 | NET-5:216 | TRUE

### NET-6
- NET-6a | P2 | NET-6:11 | TRUE [FIX]
- NET-6b | P2 | NET-6:18 | TRUE
- NET-6c | P3 | NET-6:28 | TRUE
- NET-6d | P3 | NET-6:40 | TRUE
- NET-6e | P3 | NET-6:47 | TRUE
- NET-6f | P3 | NET-6:54 | TRUE
- NET-6g | P3 | NET-6:63 | TRUE
- NET-6h | P3 | NET-6:70 | TRUE
- NET-6i | P3 | NET-6:78 | TRUE
- NET-6j | P3 | NET-6:85 | TRUE
- NET-6k | P3 | NET-6:94 | TRUE
- NET-6l | P3 | NET-6:101 | TRUE
- NET-6m | P3 | NET-6:108 | TRUE
- NET-6n | P3 | NET-6:119 | TRUE
- NET-6o | P3 | NET-6:127 | TRUE
- NET-6p | P3 | NET-6:134 | TRUE
- NET-6q | P3 | NET-6:141 | TRUE
- NET-6r | P3 | NET-6:151 | TRUE

### SEC-1
- SEC-1a | P2 | SEC-1:9 | TRUE
- SEC-1b | P2 | SEC-1:11 | TRUE
- SEC-1c | P3 | SEC-1:13 | TRUE
- SEC-1d | P3 | SEC-1:15 | TRUE
- SEC-1e | P3 | SEC-1:17 | TRUE
- SEC-1f | P3 | SEC-1:19 | TRUE
- SEC-1g | P3 | SEC-1:21 | TRUE
- SEC-1h | P3 | SEC-1:23 | TRUE
- SEC-1i | P3 | SEC-1:25 | TRUE
- SEC-1j | P3 | SEC-1:27 | TRUE [MERGE]

### SEC-2
- SEC-2a | P2 | SEC-2:9 | TRUE
- SEC-2b | P2 | SEC-2:18 | TRUE
- SEC-2c | P3 | SEC-2:27 | TRUE [СУЖЕНА]
- SEC-2d | P3 | SEC-2:36 | TRUE
- SEC-2e | P3 | SEC-2:45 | TRUE
- SEC-2f | P3 | SEC-2:53 | TRUE
- SEC-2g | P3 | SEC-2:62 | TRUE
- SEC-2h | P3 | SEC-2:71 | FALSE
- SEC-2i | P3 | SEC-2:80 | TRUE

### SEC-3
- SEC-3a | P3 | SEC-3:7 | FALSE
- SEC-3b | P3 | SEC-3:12 | TRUE
- SEC-3c | P3 | SEC-3:17 | TRUE
- SEC-3d | P3 | SEC-3:22 | TRUE
- SEC-3e | P3 | SEC-3:27 | UNCLEAR
- SEC-3f | P3 | SEC-3:32 | TRUE
- SEC-3g | P3 | SEC-3:37 | TRUE
- SEC-3h | P3 | SEC-3:42 | TRUE
- SEC-3i | P3 | SEC-3:47 | TRUE
- SEC-3j | P3 | SEC-3:52 | TRUE

### SEC-4
- SEC-4a | P2 | SEC-4:7 | TRUE
- SEC-4b | P3 | SEC-4:9 | TRUE
- SEC-4c | P3 | SEC-4:11 | TRUE
- SEC-4d | P3 | SEC-4:13 | TRUE
- SEC-4e | P3 | SEC-4:15 | TRUE
- SEC-4f | P3 | SEC-4:17 | TRUE
- SEC-4g | P3 | SEC-4:19 | TRUE
- SEC-4h | P3 | SEC-4:21 | TRUE
- SEC-4i | P3 | SEC-4:23 | TRUE [СУЖЕНА]

### SEC-5
- SEC-5a | P2 | SEC-5:9 | TRUE
- SEC-5b | P3 | SEC-5:16 | TRUE
- SEC-5c | P3 | SEC-5:22 | TRUE
- SEC-5d | P3 | SEC-5:30 | TRUE
- SEC-5e | P3 | SEC-5:36 | TRUE [FIX]
- SEC-5f | P3 | SEC-5:42 | TRUE [FIX]
- SEC-5g | P3 | SEC-5:48 | TRUE
- SEC-5h | P3 | SEC-5:54 | FALSE
- SEC-5i | P3 | SEC-5:61 | TRUE [FIX]
- SEC-5j | P3 | SEC-5:68 | FALSE

### SEC-6
- SEC-6a | P2 | SEC-6:11 | TRUE
- SEC-6b | P3 | SEC-6:24 | TRUE
- SEC-6c | P3 | SEC-6:32 | FALSE
- SEC-6d | P3 | SEC-6:44 | TRUE
- SEC-6e | P3 | SEC-6:53 | FALSE
- SEC-6f | P3 | SEC-6:62 | TRUE
- SEC-6g | P3 | SEC-6:75 | FALSE

### SEC-7
- SEC-7a | P3 | SEC-7:7 | TRUE [FIX,СУЖЕНА]
- SEC-7b | P3 | SEC-7:9 | TRUE
- SEC-7c | P3 | SEC-7:11 | FALSE
- SEC-7d | P3 | SEC-7:13 | FALSE

### UPD-1
- UPD-1a | P2 | UPD-1:7 | TRUE
- UPD-1b | P2 | UPD-1:23 | TRUE
- UPD-1c | P2 | UPD-1:39 | TRUE
- UPD-1d | P2 | UPD-1:50 | TRUE
- UPD-1e | P2 | UPD-1:72 | TRUE
- UPD-1f | P3 | UPD-1:91 | TRUE
- UPD-1g | P3 | UPD-1:106 | TRUE
- UPD-1h | P3 | UPD-1:117 | TRUE
- UPD-1i | P3 | UPD-1:132 | TRUE
- UPD-1j | P3 | UPD-1:144 | TRUE
- UPD-1k | P3 | UPD-1:162 | TRUE
- UPD-1l | P3 | UPD-1:178 | TRUE

### UPD-2
- UPD-2a | P1 | UPD-2:26 | TRUE [СУЖЕНА]
- UPD-2b | P2 | UPD-2:37 | FALSE
- UPD-2c | P2 | UPD-2:46 | TRUE
- UPD-2d | P2 | UPD-2:56 | TRUE
- UPD-2e | P2 | UPD-2:66 | TRUE
- UPD-2f | P3 | UPD-2:75 | TRUE [СУЖЕНА]
- UPD-2g | P3 | UPD-2:85 | TRUE [СУЖЕНА]
- UPD-2h | P3 | UPD-2:95 | TRUE [СУЖЕНА]
- UPD-2i | P3 | UPD-2:103 | TRUE
- UPD-2j | P3 | UPD-2:113 | TRUE
- UPD-2k | P3 | UPD-2:122 | TRUE [СУЖЕНА]
- UPD-2l | P3 | UPD-2:130 | TRUE [СУЖЕНА]
- UPD-2m | P3 | UPD-2:138 | TRUE [СУЖЕНА]

### UPD-3
- UPD-3a | P2 | UPD-3:15 | TRUE [FIX]
- UPD-3b | P2 | UPD-3:32 | TRUE
- UPD-3c | P2 | UPD-3:50 | TRUE [FIX]
- UPD-3d | P2 | UPD-3:72 | TRUE
- UPD-3e | P3 | UPD-3:90 | TRUE [FIX]
- UPD-3f | P3 | UPD-3:114 | TRUE
- UPD-3g | P3 | UPD-3:132 | TRUE

### UPD-4
- UPD-4a | P1 | UPD-4:9 | TRUE
- UPD-4b | P2 | UPD-4:15 | TRUE [FIX,MERGE]
- UPD-4c | P2 | UPD-4:21 | TRUE [MERGE]
- UPD-4d | P2 | UPD-4:27 | FALSE
- UPD-4e | P2 | UPD-4:33 | TRUE
- UPD-4f | P2 | UPD-4:39 | TRUE
- UPD-4g | P2 | UPD-4:45 | TRUE
- UPD-4h | P2 | UPD-4:51 | TRUE
- UPD-4i | P2 | UPD-4:57 | TRUE
- UPD-4j | P2 | UPD-4:63 | UNCLEAR
- UPD-4k | P2 | UPD-4:69 | TRUE [MERGE]
- UPD-4l | P2 | UPD-4:75 | TRUE [MERGE]
- UPD-4m | P2 | UPD-4:81 | TRUE
- UPD-4n | P2 | UPD-4:87 | TRUE
- UPD-4o | P2 | UPD-4:93 | TRUE [MERGE]
- UPD-4p | P2 | UPD-4:99 | TRUE
- UPD-4q | P2 | UPD-4:105 | TRUE
- UPD-4r | P2 | UPD-4:111 | TRUE
- UPD-4s | P3 | UPD-4:117 | TRUE
- UPD-4t | P3 | UPD-4:123 | TRUE
- UPD-4u | P3 | UPD-4:129 | TRUE
- UPD-4v | P3 | UPD-4:135 | FALSE
- UPD-4w | P3 | UPD-4:141 | TRUE
- UPD-4x | P3 | UPD-4:147 | TRUE
- UPD-4y | P3 | UPD-4:153 | TRUE
- UPD-4z | P3 | UPD-4:159 | TRUE
