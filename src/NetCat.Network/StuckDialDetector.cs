namespace NetCat.Network;

// Скользящее 60-секундное окно по строкам диалов sing-box'а «bind forbidden»
// для GuardedVpn-порта (план 2026-12-12-stuck-dial-watchdog, задача 1).
// Без таймеров: вся оценка ЛЕНИВАЯ — на входах Observe/CountInWindow.
public sealed class StuckDialDetector
{
    public const int WindowSeconds = 60;
    public const int Threshold = 40;
    private readonly List<long> marks = [];
    private readonly TimeProvider time;
    private int port;
    private string needle;// fast-path Observe: игла строится ОДИН раз на порт (hot path — core.Line на каждую строку), а не на каждую строку
    public StuckDialDetector(int guardedPort, TimeProvider? time = null) { port = guardedPort; needle = NeedleFor(guardedPort); this.time = time ?? TimeProvider.System; }
    public int Port => port;
    private static string NeedleFor(int guardedPort) => $"dial tcp 127.0.0.1:{guardedPort}";
    public static bool Matches(string line, int guardedPort) => Matches(line, NeedleFor(guardedPort));
    private static bool Matches(string line, string needle)
        => line.Contains(needle, StringComparison.OrdinalIgnoreCase)
            && line.Contains("bind", StringComparison.OrdinalIgnoreCase)
            && line.Contains("forbidden", StringComparison.OrdinalIgnoreCase);
    public void Observe(string line) { if (Matches(line, needle)) marks.Add(time.GetTimestamp()); }
    public int CountInWindow
    {
        get
        {
            var cutoff = TimeSpan.FromSeconds(WindowSeconds);
            var drop = 0;
            while (drop < marks.Count && time.GetElapsedTime(marks[drop]) > cutoff) drop++;// prune pattern: OpenVpnGatewayLease.ExpireIdle
            if (drop > 0) marks.RemoveRange(0, drop);
            return marks.Count;
        }
    }
    public void SetPort(int guardedPort) { port = guardedPort; needle = NeedleFor(guardedPort); marks.Clear(); }
}

// Оркестратор эскалации: волна ≥40/60с → RECONFIG с cooldown 10 мин, оценкой
// эффективности X=3 мин, 3 страйка → стоп+уведомление, сброс страйков 30 мин тишины
// (план 2026-12-12-stuck-dial-watchdog, задача 2). Без таймеров: вся оценка ЛЕНИВАЯ —
// на входах Feed/NotifyReconcileCompleted. Два потока: Feed — pump-поток core.Line,
// NotifyReconcileCompleted — поток координатора (finally reconcile) — синхронизация через _gate.
public sealed class StuckDialWatchdog
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan EvaluationWindow = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan StrikeReset = TimeSpan.FromMinutes(30);
    public const int MaxStrikes = 3;
    private const string StopLine = "WATCHDOG: 3 попытки без эффекта — вероятно, исключения портов Hyper-V; см. excludedportrange";

    private readonly StuckDialDetector _detector;
    private readonly Action<int> _onRecover;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private bool armed = true;
    private bool stopped;
    private int strikes;
    private long? lastActionAt;
    private long? lastFiredAt;
    private bool evaluationPending;
    private bool evaluated = true;
    private bool pendingAction;

    public StuckDialWatchdog(Action<int> onRecover, TimeProvider? time = null)
    {
        _onRecover = onRecover;
        _time = time ?? TimeProvider.System;
        _detector = new StuckDialDetector(0, _time);// порт задаётся через GuardedPort до первого Feed
    }

    // @844@: синхронизация порта на каждой строке лога — присваивание ТОГО ЖЕ порта буфер НЕ чистит.
    public int GuardedPort { get => _detector.Port; set { if (_detector.Port != value) _detector.SetPort(value); } }
    public bool Stopped => stopped;
    public int Strikes => strikes;
    public Action<string>? Log { get; set; }
    public Action<string>? Notify { get; set; }

    public void Feed(string line)
    {
        lock (_gate)
        {
            _detector.Observe(line);
            if (Stopped) return;
            // 1. Сброс страйков: 30 мин без ДЕЙСТВИЯ — серии прерваны. Stale-оценка
            // (evaluationPending/lastActionAt) гасится ЗДЕСЬ же: тишина рвёт серию целиком,
            // иначе латч в пределах X перезатрёт сброс в strikes=1 (carry-over M1).
            if (lastFiredAt is long fired && _time.GetElapsedTime(fired) >= StrikeReset)
            {
                strikes = 0;
                lastFiredAt = null;
                evaluationPending = false;
                lastActionAt = null;
                Log?.Invoke("WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet");
            }
            // 2. Ленивая оценка X: было ли последнее действие результативным? evaluationPending —
            // ЛАТЧ («волна вернулась в окне X»); страйк считается ОДИН раз — по истечении e>=X
            // (evaluated), иначе каждая строка волны увеличивала бы страйк. Лочит ТОЛЬКО волна
            // (count ≥ Threshold — спека возврата волны), а не фоновая строка: иначе одна фоновая
            // строка за X давала бы страйк даже исцелённой волне (ложная терминальная цепочка).
            if (lastActionAt is long action && !evaluated)
            {
                var e = _time.GetElapsedTime(action);
                if (e <= EvaluationWindow && _detector.CountInWindow >= StuckDialDetector.Threshold) evaluationPending = true;
                if (e >= EvaluationWindow)
                {
                    evaluated = true;
                    if (evaluationPending)
                    {
                        strikes++;
                        Log?.Invoke($"WATCHDOG_STUCK_DIAL evaluation=ineffective strike={strikes}/{MaxStrikes}");
                        if (strikes >= MaxStrikes) { stopped = true; Notify?.Invoke(StopLine); Log?.Invoke(StopLine); }
                        return;
                    }
                    strikes = 0;// действие было результативным — серии прерваны
                }
            }
            // 3. Волна ушла (окно опустело) — пере-взвод.
            var count = _detector.CountInWindow;
            if (count < StuckDialDetector.Threshold) { armed = true; pendingAction = false; return; }
            // 4. Cooldown истёк, волна жива — выполнить отложенное действие.
            if (pendingAction && lastActionAt is long last && _time.GetElapsedTime(last) >= Cooldown) { ExecuteAction(count); return; }
            // 5. В этой волне уже срабатывали, отложенного нет.
            if (!armed && !pendingAction) return;
            // 6. Повторное срабатывание в этой волне.
            if (armed) armed = false;
            // 7. Cooldown откладывает ДЕЙСТВИЕ (детект продолжает считаться).
            if (lastActionAt is long prev && _time.GetElapsedTime(prev) < Cooldown) { pendingAction = true; return; }
            // 8. Первое срабатывание или cooldown уже истёк.
            ExecuteAction(count);
        }
    }

    // Отложенное действие выполняется по завершении reconcile, а не только по новым строкам лога (@833@).
    // Вызывается из потока координатора (finally ExecuteReconcilePassAsync) — под тем же _gate, что и Feed.
    public void NotifyReconcileCompleted()
    {
        lock (_gate)
        {
            if (pendingAction && !stopped && _detector.CountInWindow >= StuckDialDetector.Threshold
                && (lastActionAt is not long last || _time.GetElapsedTime(last) >= Cooldown))
                ExecuteAction(_detector.CountInWindow);
        }
    }

    // _onRecover вызывается ПОД гейтом: deadlock-пути нет — RequestReconcile координатора
    // берёт syncRoot и спавнит loopTask на другом потоке, не ожидая _gate (порядок вложенности
    // всегда _gate → syncRoot; обратного syncRoot → _gate вложенного нет).
    private void ExecuteAction(int count)
    {
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            lastActionAt = now;
            lastFiredAt = now;// время последнего ДЕЙСТВИЯ восстановления (отложенное исполнение тоже обновляет; пере-взвод и cooldown-дефер — НЕТ)
            evaluated = false;
            evaluationPending = false;
            pendingAction = false;
            Log?.Invoke($"WATCHDOG_STUCK_DIAL action=reconfigure count={count} window={StuckDialDetector.WindowSeconds}s strike={strikes}/{MaxStrikes}");
            _onRecover(count);
        }
    }
}
