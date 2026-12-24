# Stuck-Dial Watchdog вЂ” Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Discord-РіРѕР»РѕСЃРѕРІРѕР№ РїРёРЅРі 5000 РјСЃ СЃР°РјРѕР»РµС‡РёС‚СЃСЏ Р·Р° в‰¤1 РјРёРЅСѓС‚Сѓ Р±РµР· СѓС‡Р°СЃС‚РёСЏ РїРѕР»СЊР·РѕРІР°С‚РµР»СЏ: РґРµС‚РµРєС‚ РІРѕР»РЅС‹ `bind forbidden` РґРёР°Р»РѕРІ sing-box'Р° РІ GuardedVpn-РїРѕСЂС‚ в†’ Р°РІС‚РѕРјР°С‚РёС‡РµСЃРєРёР№ RECONFIG (РїРѕР»РЅС‹Р№ СЂРµСЃС‚Р°СЂС‚ СЏРґСЂР°) СЃ cooldown/СЃС‚СЂР°Р№РєР°В­РјРё/СЌСЃРєР°Р»Р°С†РёРµР№.

**Architecture:** Р§РёСЃС‚С‹Р№ РґРµС‚РµРєС‚РѕСЂ (РјР°С‚С‡РµСЂ + СЃРєРѕР»СЊР·СЏС‰РµРµ 60-СЃРµРєСѓРЅРЅРЅРѕРµ РѕРєРЅРѕ, РєРѕР»СЊС†РµРІРѕР№ Р±СѓС„РµСЂ РјРµС‚РѕРє) в†’ РѕСЂРєРµСЃС‚СЂР°С‚РѕСЂ СЌСЃРєР°Р»Р°С†РёРё (cooldown 10 РјРёРЅ, РѕРєРЅРѕ РѕС†РµРЅРєРё X=3 РјРёРЅ, 3 СЃС‚СЂР°Р№РєР° в†’ СЃС‚РѕРї+СѓРІРµРґРѕРјР»РµРЅРёРµ, СЃР±СЂРѕСЃ СЃС‚СЂР°Р№РєРѕРІ 30 РјРёРЅ С‚РёС€РёРЅС‹) в†’ С…СѓРє РІ `core.Line +=` RouterService в†’ РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРёРµ С‡РµСЂРµР· `IRouterRuntime.StuckDialRecovery` СЃРѕР±С‹С‚РёРµ в†’ `RuntimeCoordinator.RequestReconcile(ReconcileReason.StuckDialWatchdog)` (СЃСѓС‰РµСЃС‚РІСѓСЋС‰РёР№ РѕС‚Р»РѕР¶РµРЅРЅС‹Р№ РјРµС…Р°РЅРёР·Рј pendingReconcile/wakeSignal :153-175).

**Tech Stack:** C#/.NET 8 (net8.0-windows), xUnit, `TimeProvider` (fake clock `ManualTime` вЂ” РїР°С‚С‚РµСЂРЅ Candidate19StateTests.cs:86-87, С‚РѕР»СЊРєРѕ ticks).

**Spec:** `docs/superpowers/specs/2026-12-11-stuck-dial-watchdog-design.md`

## Global Constraints

- РўР°Р№РјРёРЅРіРё (РґРѕСЃР»РѕРІРЅРѕ РёР· СЃРїРµРєР°): РѕРєРЅРѕ РґРµС‚РµРєС‚Р° **60 СЃ**, РїРѕСЂРѕРі **в‰Ґ40** СЃРѕРІРїР°РІС€РёС… СЃС‚СЂРѕРє; cooldown РґРµР№СЃС‚РІРёСЏ **10 РјРёРЅ**; РѕРєРЅРѕ РѕС†РµРЅРєРё СЌС„С„РµРєС‚РёРІРЅРѕСЃС‚Рё **X=3 РјРёРЅ**; СЃС‚РѕРї РїРѕСЃР»Рµ **3 СЃС‚СЂР°Р№РєРѕРІ**; СЃР±СЂРѕСЃ СЃС‚СЂР°Р№РєРѕРІ **30 РјРёРЅ** Р±РµР· СЃСЂР°Р±Р°С‚С‹РІР°РЅРёСЏ.
- РњР°С‚С‡РµСЂ: `dial tcp 127.0.0.1:{guardedPort}` + `bind` + `forbidden`, **OrdinalIgnoreCase**, С‚РѕР»РµСЂР°РЅС‚РµРЅ Рє РІР°СЂРёР°С†РёСЏРј С‚РµРєСЃС‚Р° РІРѕРєСЂСѓРі РїРѕСЂС‚Р° (SEC-7b/ERR-10). `PortStartup.IsCollision` РќР• РёСЃРїРѕР»СЊР·РѕРІР°С‚СЊ (С‚СЂРµР±СѓРµС‚ `listen`).
- РЎС‚СЂРѕРєРё Р»РѕРіРѕРІ: РґРµР№СЃС‚РІРёРµ вЂ” `WATCHDOG_STUCK_DIAL action=reconfigure count=N window=60s strike=k/3`; СЃС‚РѕРї вЂ” `WATCHDOG: 3 РїРѕРїС‹С‚РєРё Р±РµР· СЌС„С„РµРєС‚Р° вЂ” РІРµСЂРѕСЏС‚РЅРѕ, РёСЃРєР»СЋС‡РµРЅРёСЏ РїРѕСЂС‚РѕРІ Hyper-V; СЃРј. excludedportrange`; СЃР±СЂРѕСЃ СЃС‚СЂР°Р№РєРѕРІ вЂ” `WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet`.
- **Р‘РµР· С‚Р°Р№РјРµСЂРѕРІ**: РІСЃСЏ РѕС†РµРЅРєР° (X-РѕРєРЅРѕ, cooldown, СЃР±СЂРѕСЃ СЃС‚СЂР°Р№РєРѕРІ) вЂ” Р›Р•РќРР’РђРЇ, РЅР° РІС…РѕРґРµ `Feed`/`NotifyReconcileCompleted` (ManualTime ticks-only РґРѕСЃС‚Р°С‚РѕС‡РЅРѕ; CreateTimer РЅРµ РїРµСЂРµРѕРїСЂРµРґРµР»СЏРµС‚СЃСЏ).
- Р РµРµРЅС‚РµСЂР°Р±РµР»СЊРЅРѕСЃС‚СЊ: РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРёРµ РќР• Р·РѕРІС‘С‚ ReconfigureInternal СЂРµРµРЅС‚СЂР°РЅС‚РЅРѕ вЂ” С‚РѕР»СЊРєРѕ С‡РµСЂРµР· `RequestReconcile` (РѕС‚Р»РѕР¶РµРЅРЅС‹Р№ pass drained РїРѕРґ reconcileGate). РћС‚Р»РѕР¶РµРЅРЅРѕРµ РґРµР№СЃС‚РІРёРµ РІС‹РїРѕР»РЅСЏРµС‚СЃСЏ РїРѕ Р·Р°РІРµСЂС€РµРЅРёРё reconcile вЂ” С…СѓРє `NotifyWatchdogReconcileCompleted` РІ finally `ExecuteReconcilePassAsync` (:535), РќР• С‚РѕР»СЊРєРѕ РїРѕ РЅРѕРІС‹Рј СЃС‚СЂРѕРєР°Рј Р»РѕРіР° (РЅСЋР°РЅСЃ РїРѕР»СЊР·РѕРІР°С‚РµР»СЏ @833@).
- Р”РµСЂРµРІРѕ СЂРµРїРѕР·РёС‚РѕСЂРёСЏ Р“Р РЇР—РќРћР• (~200 modified + ~120 untracked): `git add` РўРћР›Р¬РљРћ С„Р°Р№Р»С‹ Р·Р°РґР°С‡Рё, РЅРёРєРѕРіРґР° `-A`.
- РўРµСЃС‚С‹: `ManualTime : TimeProvider` (ticks) вЂ” РєРѕРїРёСЏ РёР· Candidate19StateTests.cs:86-87 РІРЅСѓС‚СЂРё РЅРѕРІРѕРіРѕ С‚РµСЃС‚-С„Р°Р№Р»Р°.

## Review Focus

1. **Р РµР°Р»Р»РѕРєР°С†РёСЏ guarded-РїРѕСЂС‚Р° РїСЂРё reconfigure** (INTERNAL_PORT_REALLOCATE :431-445) вЂ” РґРµС‚РµРєС‚РѕСЂ РґРѕР»Р¶РµРЅ РїРµСЂРµС†РµР»РёС‚СЊСЃСЏ, Р±СѓС„РµСЂ СЃС‚Р°СЂС‹С… СЃС‚СЂРѕРє РѕС‡РёСЃС‚РёС‚СЊ. в†’ РўРµСЃС‚ 6 (`SetPortClearsBufferAndRetargets`).
2. **РўРёС…РёР№ РїРѕС‚РѕРє Р»РѕРіРѕРІ РїРѕСЃР»Рµ reconcile** вЂ” РѕС‚Р»РѕР¶РµРЅРЅРѕРµ РґРµР№СЃС‚РІРёРµ РґРѕР»Р¶РЅРѕ РІС‹РїРѕР»РЅРёС‚СЊСЃСЏ РїРѕ `NotifyReconcileCompleted`, Р° РЅРµ С‚РѕР»СЊРєРѕ РїРѕ СЃС‚СЂРѕРєР°Рј. в†’ РўРµСЃС‚ 13.
3. **Р’РѕР»РЅР° РІРЅСѓС‚СЂРё cooldown** вЂ” РґРµС‚РµРєС‚ РїСЂРѕРґРѕР»Р¶Р°РµС‚ СЃС‡РёС‚Р°С‚СЊ (cooldown РѕРіСЂР°РЅРёС‡РёРІР°РµС‚ Р”Р•Р™РЎРўР’РР•), РґРµР№СЃС‚РІРёРµ РѕС‚РєР»Р°РґС‹РІР°РµС‚СЃСЏ Рё РІС‹РїРѕР»РЅСЏРµС‚СЃСЏ РїРѕСЃР»Рµ cooldown. в†’ РўРµСЃС‚С‹ 8, 9.
4. **РЎР±РѕР№ VLESS-upstream (РґСЂСѓРіРѕР№ С‚РµРєСЃС‚ РѕС€РёР±РєРё)** вЂ” РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРёРµ РќР• Р·Р°РїСѓСЃРєР°РµС‚СЃСЏ (upstream-РЅРѕРіР° РїР°РґР°РµС‚ РІРЅСѓС‚СЂРё GuardedVpn, РґРёР°Р» sing-box'Р° СѓСЃРїРµС€РµРЅ). в†’ РўРµСЃС‚ 14.
5. **РћРґРёРЅ РїР»РѕС…РѕР№ С‡Р°СЃ РЅРµ РёСЃС‡РµСЂРїС‹РІР°РµС‚ Р»РёРјРёС‚ РЅР°РІСЃРµРіРґР°** вЂ” 30 РјРёРЅ Р±РµР· СЃСЂР°Р±Р°С‚С‹РІР°РЅРёСЏ РѕР±РЅСѓР»СЏСЋС‚ СЃС‚СЂР°Р№РєРё. в†’ РўРµСЃС‚ 12.

## File Structure

- **Create** `src\NetCat.Network\StuckDialDetector.cs` вЂ” `StuckDialDetector` (С‡РёСЃС‚С‹Р№ СЃС‡С‘С‚С‡РёРє: РјР°С‚С‡РµСЂ + 60-СЃ РѕРєРЅРѕ) Рё `StuckDialWatchdog` (РѕСЂРєРµСЃС‚СЂР°С‚РѕСЂ СЌСЃРєР°Р»Р°С†РёРё). РћРґРёРЅ С„Р°Р№Р»: РґРµС‚РµРєС‚РѕСЂ Рё РµРіРѕ РѕСЂРєРµСЃС‚СЂР°С‚РѕСЂ РјРµРЅСЏСЋС‚СЃСЏ РІРјРµСЃС‚Рµ.
- **Modify** `src\NetCat.Core\RuntimeOrchestration.cs:47-69` вЂ” `ReconcileReason` + Р·РЅР°С‡РµРЅРёРµ `StuckDialWatchdog`.
- **Modify** `src\NetCat.Network\RuntimeInterfaces.cs:11-50` вЂ” `IRouterRuntime`: `event Action<int>? StuckDialRecovery` (default no-op) + `void NotifyWatchdogReconcileCompleted()` (default no-op), РїРѕ РѕР±СЂР°Р·С†Сѓ `:13`/`:16`.
- **Modify** `src\NetCat.Network\RouterService.cs` вЂ” РїРѕР»Рµ watchdog + Р»РµРЅРёРІРѕРµ СЃРѕР·РґР°РЅРёРµ; С…СѓРє РІ `core.Line +=` (:457-460); СЃРѕР±С‹С‚РёРµ `StuckDialRecovery`; СЂРµР°Р»РёР·Р°С†РёСЏ `NotifyWatchdogReconcileCompleted`; СЃРёРЅС…СЂРѕРЅРёР·Р°С†РёСЏ РїРѕСЂС‚Р° РЅР° РєР°Р¶РґРѕР№ СЃС‚СЂРѕРєРµ.
- **Modify** `src\NetCat.Network\RuntimeCoordinator.cs` вЂ” wiring СЃРѕР±С‹С‚РёСЏ в†’ `RequestReconcile` (СЂСЏРґРѕРј СЃ :137-148); РІС‹Р·РѕРІ `NotifyWatchdogReconcileCompleted` РІ finally :535.
- **Test** `tests\NetCat.Tests\StuckDialWatchdogTests.cs` вЂ” С‚РµСЃС‚С‹ 1-16 (РЅРѕРІС‹Р№ С„Р°Р№Р»; `ManualTime` РІРЅСѓС‚СЂРё).

## Interfaces

```csharp
// StuckDialDetector.cs
public sealed class StuckDialDetector
{
    public const int WindowSeconds = 60;
    public const int Threshold = 40;
    public StuckDialDetector(int guardedPort, TimeProvider? time = null); // time ??= TimeProvider.System
    public int Port { get; }
    public static bool Matches(string line, int guardedPort);
    public void Observe(string line);              // match в†’ push GetTimestamp() РІ Р±СѓС„РµСЂ
    public int CountInWindow { get; }              // prune РїРѕ GetElapsedTime(60s) в†’ count
    public void SetPort(int guardedPort);          // СЃРјРµРЅР° РїРѕСЂС‚Р° в†’ Р±СѓС„РµСЂ РѕС‡РёС‰Р°РµС‚СЃСЏ
}

public sealed class StuckDialWatchdog
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan EvaluationWindow = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan StrikeReset = TimeSpan.FromMinutes(30);
    public const int MaxStrikes = 3;
    public StuckDialWatchdog(Action<int> onRecover, TimeProvider? time = null);
    public int GuardedPort { get => _detector.Port; set { if (_detector.Port != value) _detector.SetPort(value); } }
    public void Feed(string line);                 // РёР· core.Line handler
    public void NotifyReconcileCompleted();        // РѕС‚Р»РѕР¶РµРЅРЅРѕРµ РґРµР№СЃС‚РІРёРµ РїРѕСЃР»Рµ reconcile
    public bool Stopped { get; }
    public int Strikes { get; }
    public Action<string>? Log { get; set; }
    public Action<string>? Notify { get; set; }
}
```

РЎРѕСЃС‚РѕСЏРЅРёРµ `StuckDialWatchdog` (РїРёРЅ вЂ” СЂРµР°Р»РёР·Р°С†РёСЏ РЅРµ РґРѕР»Р¶РЅР° РѕС‚РєР»РѕРЅСЏС‚СЊСЃСЏ):
`_detector`, `_onRecover`, `_time`, `armed=true`, `stopped=false`, `strikes=0`, `lastActionAt:long?`, `lastFiredAt:long?`, `evaluationPending=false`, `evaluated=true`, `pendingAction=false`.

- `Feed(line)`: `_detector.Observe(line)`; РµСЃР»Рё `Stopped` в†’ return.
  1. **РЎР±СЂРѕСЃ СЃС‚СЂР°Р№РєРѕРІ**: РµСЃР»Рё `lastFiredAt!=null && GetElapsedTime(lastFiredAt)>=StrikeReset` в†’ `strikes=0; lastFiredAt=null; Log("WATCHDOG_STUCK_DIAL strikes=0 reason=30min-quiet")`.
  2. **Р›РµРЅРёРІР°СЏ РѕС†РµРЅРєР° X**: РµСЃР»Рё `lastActionAt!=null && !evaluated`: `e=GetElapsedTime(lastActionAt)`; РµСЃР»Рё `e<=EvaluationWindow && _detector.CountInWindow>0` в†’ `evaluationPending=true`; РµСЃР»Рё `e>=EvaluationWindow` в†’ `evaluated=true`; `evaluationPending` ? (`strikes++`; `Log($"WATCHDOG_STUCK_DIAL evaluation=ineffective strike={strikes}/3")`; РµСЃР»Рё `strikes>=MaxStrikes` в†’ `stopped=true`; `Notify(stop-line)`; `Log(stop-line)`; return) : (`strikes=0` вЂ” РґРµР№СЃС‚РІРёРµ Р±С‹Р»Рѕ СЂРµР·СѓР»СЊС‚Р°С‚РёРІРЅС‹Рј, СЃРµСЂРёРё РїСЂРµСЂРІР°РЅС‹).
  3. `count=_detector.CountInWindow`; РµСЃР»Рё `count<Threshold` в†’ `armed=true; pendingAction=false; return` (РІРѕР»РЅР° СѓС€Р»Р° вЂ” РїРµСЂРµ-РІР·РІРѕРґ).
  4. Р•СЃР»Рё `pendingAction && lastActionAt!=null && GetElapsedTime(lastActionAt)>=Cooldown` в†’ `ExecuteAction(count); return` (cooldown РёСЃС‚С‘Рє, РІРѕР»РЅР° Р¶РёРІР° вЂ” РІС‹РїРѕР»РЅРёС‚СЊ РѕС‚Р»РѕР¶РµРЅРЅРѕРµ РґРµР№СЃС‚РІРёРµ).
  5. Р•СЃР»Рё `!armed && !pendingAction` в†’ return (РІ СЌС‚РѕР№ РІРѕР»РЅРµ СѓР¶Рµ СЃСЂР°Р±Р°С‚С‹РІР°Р»Рё, РѕС‚Р»РѕР¶РµРЅРЅРѕРіРѕ РЅРµС‚).
  6. Р•СЃР»Рё `armed` в†’ `armed=false;` (РїРѕРІС‚РѕСЂРЅРѕРµ СЃСЂР°Р±Р°С‚С‹РІР°РЅРёРµ РІ СЌС‚РѕР№ РІРѕР»РЅРµ; lastFiredAt С„РёРєСЃРёСЂСѓРµС‚СЃСЏ РўРћР›Р¬РљРћ РІ ExecuteAction).
  7. Р•СЃР»Рё `lastActionAt!=null && GetElapsedTime(lastActionAt)<Cooldown` в†’ `pendingAction=true; return` (cooldown РѕС‚РєР»Р°РґС‹РІР°РµС‚ Р”Р•Р™РЎРўР’РР•, РґРµС‚РµРєС‚ РїСЂРѕРґРѕР»Р¶Р°РµС‚ СЃС‡РёС‚Р°С‚СЊСЃСЏ).
  8. `ExecuteAction(count)` (РїРµСЂРІРѕРµ СЃСЂР°Р±Р°С‚С‹РІР°РЅРёРµ РёР»Рё cooldown СѓР¶Рµ РёСЃС‚С‘Рє).
- `NotifyReconcileCompleted()`: РµСЃР»Рё `pendingAction && !stopped && _detector.ThresholdReached-equivalent (CountInWindow>=Threshold) && (lastActionAt==null || GetElapsedTime(lastActionAt)>=Cooldown)` в†’ `ExecuteAction(CountInWindow)`.
- `ExecuteAction(count)`: `lastActionAt=now; lastFiredAt=now; evaluated=false; evaluationPending=false; pendingAction=false;` вЂ” lastFiredAt = РІСЂРµРјСЏ РїРѕСЃР»РµРґРЅРµРіРѕ Р”Р•Р™РЎРўР’РРЇ РІРѕСЃСЃС‚Р°РЅРѕРІР»РµРЅРёСЏ (РѕС‚ РЅРµРіРѕ СЃС‡РёС‚Р°СЋС‚СЃСЏ 30 РјРёРЅ СЃР±СЂРѕСЃР° СЃС‚СЂР°Р№РєРѕРІ; РѕС‚Р»РѕР¶РµРЅРЅРѕРµ РёСЃРїРѕР»РЅРµРЅРёРµ С‚РѕР¶Рµ РµРіРѕ РѕР±РЅРѕРІР»СЏРµС‚; РїРµСЂРµ-РІР·РІРѕРґ Рё cooldown-РґРµС„РµСЂ вЂ” РќР•Рў). `Log($"WATCHDOG_STUCK_DIAL action=reconfigure count={count} window=60s strike={strikes}/3")`; `_onRecover(count)`.

RouterService-РёРЅС‚РµРіСЂР°С†РёСЏ (РїРёРЅ):
```csharp
private StuckDialWatchdog? stuckDialWatchdog;
public event Action<int>? StuckDialRecovery;
public void NotifyWatchdogReconcileCompleted() => stuckDialWatchdog?.NotifyReconcileCompleted();
// РІ core.Line handler (:457-460), РїРѕСЃР»Рµ ObserveEndpointFailure(line):
//   stuckDialWatchdog ??= new StuckDialWatchdog(count => { ResetResourceFailures(); StuckDialRecovery?.Invoke(count); })
//       { Log = l => Log?.Invoke(l), Notify = l => Log?.Invoke(l) };
//   stuckDialWatchdog.GuardedPort = guardedVpn?.Port ?? 0;   // РїРµСЂРµС†РµР»РєР° РЅР° РєР°Р¶РґРѕР№ СЃС‚СЂРѕРєРµ; SetPort С‡РёСЃС‚РёС‚ Р±СѓС„РµСЂ С‚РѕР»СЊРєРѕ РїСЂРё СЃРјРµРЅРµ
//   stuckDialWatchdog.Feed(line);
```

RuntimeCoordinator-РёРЅС‚РµРіСЂР°С†РёСЏ (РїРёРЅ):
- РљРѕРЅСЃС‚СЂСѓРєС‚РѕСЂ (СЂСЏРґРѕРј СЃ :137-148): `router.StuckDialRecovery += _ => RequestReconcile(ReconcileReason.StuckDialWatchdog);`
- `ExecuteReconcilePassAsync` finally (:535), РџРћРЎР›Р• lock-Р±Р»РѕРєР°: `RouterRuntime.NotifyWatchdogReconcileCompleted();`

---

### Task 1: StuckDialDetector вЂ” С‡РёСЃС‚С‹Р№ СЃС‡С‘С‚С‡РёРє

**Files:**
- Create: `src\NetCat.Network\StuckDialDetector.cs` (С‚РѕР»СЊРєРѕ РєР»Р°СЃСЃ `StuckDialDetector`)
- Test: `tests\NetCat.Tests\StuckDialWatchdogTests.cs` (СЃРѕР·РґР°С‚СЊ; `ManualTime` РІРЅСѓС‚СЂРё)

**Interfaces:**
- Consumes: вЂ” (РїРµСЂРІС‹Р№ С‚Р°СЃРє).
- Produces: `StuckDialDetector` СЃ СЃРёРіРЅР°С‚СѓСЂР°РјРё РёР· СЂР°Р·РґРµР»Р° Interfaces (РёСЃРїРѕР»СЊР·СѓРµС‚СЃСЏ Task 2).

- [x] **Step 1: Write the failing tests** вЂ” РІ РЅРѕРІРѕРј С„Р°Р№Р»Рµ: `ManualTime : TimeProvider` (РєРѕРїРёСЏ Candidate19StateTests.cs:86-87) + 6 С‚РµСЃС‚РѕРІ:
  1. `BurstOf40Within60SecondsReachesThreshold` вЂ” 40 СЃС‚СЂРѕРє РІРёРґР° `... dial tcp 127.0.0.1:54152: bind: An attempt was made to access a socket in a way forbidden by its access permissions.` (Advance < 60 СЃ РјРµР¶РґСѓ) в†’ `Assert.Equal(40, d.CountInWindow)`.
  2. `ThirtyNineMatchingLinesStayBelowThreshold` вЂ” 39 СЃС‚СЂРѕРє в†’ `CountInWindow==39`.
  3. `BackgroundRateNeverReachesThreshold` вЂ” 12 СЃС‚СЂРѕРє/РјРёРЅ Г— 5 РјРёРЅ (Advance 5 СЃ РјРµР¶РґСѓ) в†’ `CountInWindow <= 12`.
  4. `WindowPrunesOlderThan60Seconds` вЂ” 40 СЃС‚СЂРѕРє РІ t0; `Advance(61s)`; РѕРґРЅР° РЅРѕРІР°СЏ в†’ `CountInWindow==1`.
  5. `MatchesIsCaseInsensitiveAndToleratesVariations` вЂ” РїРѕР»РЅР°СЏ WSAEACCES-СЃС‚СЂРѕРєР°, РєРѕСЂРѕС‚РєР°СЏ `dial tcp 127.0.0.1:54152: bind forbidden`, `DIAL TCP 127.0.0.1:54152 ... FORBIDDEN` в†’ `Matches==true`; СЃС‚СЂРѕРєР° СЃ РґСЂСѓРіРёРј РїРѕСЂС‚РѕРј в†’ false; Р±РµР· `bind` в†’ false; Р±РµР· `forbidden` в†’ false.
  6. `SetPortClearsBufferAndRetargets` вЂ” 40 СЃС‚СЂРѕРє РїРѕСЂС‚Р° 54152; `SetPort(59627)` в†’ `CountInWindow==0`; СЃС‚СЂРѕРєР° РїРѕСЂС‚Р° 59627 в†’ `CountInWindow==1`.
- [x] **Step 2: Run tests to verify they fail**

Run: `dotnet test NetCat.sln --filter "FullyQualifiedName~StuckDialWatchdogTests"` (global.json dance: Move-Item global.json global.json.bak; `$env:DOTNET_ROLL_FORWARD='LatestMajor'`)
Expected: BUILD FAIL / "StuckDialDetector" not found.
- [x] **Step 3: Implement `StuckDialDetector`** вЂ” Р±СѓС„РµСЂ = `List<long>` (РјРµС‚РєРё `time.GetTimestamp()`); `Observe`: `Matches` в†’ push; `CountInWindow`: prune С…РІРѕСЃС‚Р°, РіРґРµ `time.GetElapsedTime(mark) > TimeSpan.FromSeconds(WindowSeconds)` (РїР°С‚С‚РµСЂРЅ OpenVpnGatewayLease.cs:123-126); `Matches` вЂ” С‚СЂРё `Contains(..., StringComparison.OrdinalIgnoreCase)` РёР· Global Constraints; `SetPort` вЂ” СЃРјРµРЅР° РїРѕСЂС‚Р° + Р±СѓС„РµСЂ.Clear(); РєРѕРЅСЃС‚СЂСѓРєС‚РѕСЂ `time ??= TimeProvider.System`.
- [x] **Step 4: Run tests to verify they pass** вЂ” С‚РѕС‚ Р¶Рµ С„РёР»СЊС‚СЂ; Expected: 6 PASSED.
- [x] **Step 5: Commit**

```bash
git add src/NetCat.Network/StuckDialDetector.cs tests/NetCat.Tests/StuckDialWatchdogTests.cs
git commit -m "feat: StuckDialDetector вЂ” С‡РёСЃС‚С‹Р№ СЃС‡С‘С‚С‡РёРє РІРѕР»РЅ bind-forbidden (60s/в‰Ґ40)"
```

---

### Task 2: StuckDialWatchdog вЂ” СЌСЃРєР°Р»Р°С†РёСЏ (cooldown/СЃС‚СЂР°Р№РєРё/СЃС‚РѕРї)

**Files:**
- Modify: `src\NetCat.Network\StuckDialDetector.cs` (РґРѕР±Р°РІРёС‚СЊ РєР»Р°СЃСЃ `StuckDialWatchdog`)
- Test: `tests\NetCat.Tests\StuckDialWatchdogTests.cs` (+9 С‚РµСЃС‚РѕРІ)

**Interfaces:**
- Consumes: `StuckDialDetector` (Task 1): `Observe/CountInWindow/SetPort/Port`.
- Produces: `StuckDialWatchdog` СЃ СЃРёРіРЅР°С‚СѓСЂР°РјРё Рё state machine РёР· Interfaces (РёСЃРїРѕР»СЊР·СѓРµС‚СЃСЏ Task 3); `onRecover(int count)` РІС‹Р·С‹РІР°РµС‚СЃСЏ РЅР° РґРµР№СЃС‚РІРёРµ.

- [x] **Step 1: Write the failing tests** вЂ” 9 С‚РµСЃС‚РѕРІ (fake clock, `onRecover`ж”¶й›†count РІ СЃРїРёСЃРѕРє):
  7. `WaveFiresRecoveryOncePerWave` вЂ” 40 СЃС‚СЂРѕРє в†’ `onRecover` РІС‹Р·РІР°РЅ СЂРѕРІРЅРѕ 1 СЂР°Р· СЃ count=40; РµС‰С‘ 10 matching СЃС‚СЂРѕРє в†’ РїРѕ-РїСЂРµР¶РЅРµРјСѓ 1 РІС‹Р·РѕРІ (armed).
  8. `CooldownDefersSecondAction` вЂ” РІРѕР»РЅР° в†’ РґРµР№СЃС‚РІРёРµ#1; РІРѕР»РЅР° СѓС€Р»Р° (39-СЃС‚СЂРѕРє С‚РёС€РёРЅР° + Advance 90 СЃ); РЅРѕРІР°СЏ РІРѕР»РЅР° С‡РµСЂРµР· 2 РјРёРЅ в†’ РґРµР№СЃС‚РІРёСЏ РќР•Рў (pendingAction); Advance РґРѕ 10+ РјРёРЅ РѕС‚ РґРµР№СЃС‚РІРёСЏ#1 + matching СЃС‚СЂРѕРєР° в†’ РґРµР№СЃС‚РІРёРµ#2.
  9. `StrikeWhenWaveReturnsWithinEvaluationWindow` вЂ” РґРµР№СЃС‚РІРёРµ#1 РІ T; РІРѕР»РЅР° РІ T+2 РјРёРЅ (в‰Ґ40 СЃС‚СЂРѕРє, РЅРѕ armed СѓР¶Рµ СЃР±СЂРѕС€РµРЅ вЂ” РЅРѕРІР°СЏ РІРѕР»РЅР° РїРѕСЃР»Рµ СѓС…РѕРґР°); Feed РЅР° T+3.1 РјРёРЅ в†’ `Strikes==1` (evaluation=ineffective РІ Р»РѕРіРµ).
  10. `EffectiveActionResetsStrikes` вЂ” РґРµР№СЃС‚РІРёРµ#1; РІРѕР»РЅР° РЅРµ РІРµСЂРЅСѓР»Р°СЃСЊ РІ X; РЅРѕРІР°СЏ РІРѕР»РЅР° С‡РµСЂРµР· 5 РјРёРЅ в†’ РїРѕСЃР»Рµ РѕС†РµРЅРєРё `Strikes==0`.
  11. `ThreeStrikesStopWatchdogAndNotify` вЂ” 3 Р±РµР·СЂРµР·СѓР»СЊС‚Р°С‚РЅС‹С… С†РёРєР»Р° в†’ `Stopped==true`; `Notify` РІС‹Р·РІР°РЅР° СЃРѕ СЃС‚СЂРѕРєРѕР№ В«3 РїРѕРїС‹С‚РєРё Р±РµР· СЌС„С„РµРєС‚Р°В»; Р»РѕРі СЃРѕРґРµСЂР¶РёС‚ stop-СЃС‚СЂРѕРєСѓ; С‡РµС‚РІС‘СЂС‚Р°СЏ РІРѕР»РЅР° в†’ Р±РµР· РґРµР№СЃС‚РІРёР№.
  12. `StrikesResetAfterThirtyMinutesQuiet` вЂ” 2 СЃС‚СЂР°Р№РєР° (С†РёРєР»С‹ 9-11 РґРѕ РґРІСѓС…); `Advance(31min)`; Feed в†’ `Strikes==0` + Р»РѕРі `strikes=0 reason=30min-quiet`.
  13. `NotifyReconcileCompletedExecutesDeferredPending` вЂ” РґРµР№СЃС‚РІРёРµ#1; РІРѕР»РЅР° РІ cooldown в†’ pendingAction; Feed matching-СЃС‚СЂРѕРє + `NotifyReconcileCompleted()` РґРѕ РёСЃС‚РµС‡РµРЅРёСЏ cooldown в†’ Р±РµР· РґРµР№СЃС‚РІРёСЏ; Advance Р·Р° cooldown + Feed matching-СЃС‚СЂРѕРє (РІРѕР»РЅР° Р¶РёРІР°, CountInWindowв‰Ґ40) + `NotifyReconcileCompleted()` в†’ РґРµР№СЃС‚РІРёРµ#2 (С‚РёС…РёР№ РїРѕС‚РѕРє Р»РѕРіРѕРІ вЂ” РЅСЋР°РЅСЃ @833@).
  14. `VlessUpstreamFailureNeverFires` вЂ” СЃС‚СЂРѕРєРё `connection: open connection ... outbound/vless[vpn-user]: dial tcp 64.188.72.52:443: EOF` Рё РїСЂРѕС‡РёРµ Р±РµР· `bind forbidden` Рє guarded-РїРѕСЂС‚Сѓ в†’ `onRecover` 0 СЂР°Р·.
  15. `LogLineFormat` вЂ” РїРѕСЃР»Рµ РґРµР№СЃС‚РІРёСЏ Р»РѕРі СЃРѕРґРµСЂР¶РёС‚ СЂРѕРІРЅРѕ `WATCHDOG_STUCK_DIAL action=reconfigure count=40 window=60s strike=0/3`.
- [x] **Step 2: Run tests to verify they fail** вЂ” Expected: 7-15 FAIL (РєР»Р°СЃСЃР° РЅРµС‚), 1-6 PASS.
- [x] **Step 3: Implement `StuckDialWatchdog`** вЂ” СЂРѕРІРЅРѕ state machine РёР· СЂР°Р·РґРµР»Р° Interfaces (8 С€Р°РіРѕРІ Feed + NotifyReconcileCompleted + ExecuteAction). `GuardedPort` setter = guard: `if (_detector.Port != value) _detector.SetPort(value);` вЂ” РїСЂРёСЃРІР°РёРІР°РЅРёРµ РўРћР“Рћ Р–Р• РїРѕСЂС‚Р° РЅР° РєР°Р¶РґРѕР№ СЃС‚СЂРѕРєРµ Р»РѕРіР° РќР• РґРѕР»Р¶РЅРѕ С‡РёСЃС‚РёС‚СЊ Р±СѓС„РµСЂ (РЅСЋР°РЅСЃ @844@). РЎСЃС‹Р»РѕС‡РЅС‹Рµ РїРѕР»СЏ `Log`/`Notify` РјРѕРіСѓС‚ Р±С‹С‚СЊ null (null-safe invoke).
- [x] **Step 4: Run tests to verify they pass** вЂ” Expected: 15 PASSED.
- [x] **Step 5: Commit**

```bash
git add src/NetCat.Network/StuckDialDetector.cs tests/NetCat.Tests/StuckDialWatchdogTests.cs
git commit -m "feat: StuckDialWatchdog вЂ” cooldown 10Рј/X=3Рј/3 СЃС‚СЂР°Р№РєР°/СЃР±СЂРѕСЃ 30Рј"
```

---

### Task 3: Wiring вЂ” RouterService + RuntimeCoordinator + enum

**Files:**
- Modify: `src\NetCat.Core\RuntimeOrchestration.cs:47-69` (+`StuckDialWatchdog` РІ enum)
- Modify: `src\NetCat.Network\RuntimeInterfaces.cs:11-50` (+2 С‡Р»РµРЅР° IRouterRuntime СЃ default no-op)
- Modify: `src\NetCat.Network\RouterService.cs` (РїРѕР»Рµ, С…СѓРє :457-460, СЃРѕР±С‹С‚РёРµ, NotifyWatchdogReconcileCompleted вЂ” РїРёРЅ-РєРѕРґС‹ РІ Interfaces)
- Modify: `src\NetCat.Network\RuntimeCoordinator.cs` (wiring :137-148; finally :535)
- Test: `tests\NetCat.Tests\StuckDialWatchdogTests.cs` (+1 С‚РµСЃС‚)

**Interfaces:**
- Consumes: `StuckDialWatchdog` (Task 2); `RequestReconcile` (RuntimeCoordinator.cs:153); `ResetResourceFailures` (RouterService, IRouterRuntime:16); `ReconcileReason` enum.
- Produces: СЂР°Р±РѕС‚Р°СЋС‰РёР№ С„РёС‡Сѓ-РїСѓС‚СЊ: СЃС‚СЂРѕРєР° sing-box в†’ РґРµС‚РµРєС‚ в†’ СЂРµСЃС‚Р°СЂС‚ СЏРґСЂР°. UI-РІРёРґРёРјРѕСЃС‚СЊ: `RouterService.Log`/`Notify` в†’ СЃСѓС‰РµСЃС‚РІСѓСЋС‰РёР№ РїРѕС‚РѕРє Р»РѕРіРѕРІ (diagnostic.log + UI).

- [x] **Step 1: Write the failing test** вЂ” 16. `NotifyWatchdogReconcileCompletedIsNullSafe` вЂ” `IRouterRuntime fake` Р±РµР· watchdog в†’ РІС‹Р·РѕРІ РЅРµ Р±СЂРѕСЃР°РµС‚; `RouterService` РґРѕ РїРµСЂРІРѕРіРѕ core.Line в†’ `NotifyWatchdogReconcileCompleted()` РЅРµ Р±СЂРѕСЃР°РµС‚. (Wiring-С‚РµСЃС‚ РЅР°РјРµСЂРµРЅРЅРѕ РјРёРЅРёРјР°Р»СЊРЅС‹Р№: РїСѓС‚СЊ Feedв†’Reconcile РїРѕРєСЂС‹С‚ С‚РµСЃС‚Р°РјРё 7-15 РЅР° СѓСЂРѕРІРЅРµ watchdog + smoke РІ Task 4.)
- [x] **Step 2: Run to verify fail** вЂ” Expected: FAIL (С‡Р»РµРЅР° РёРЅС‚РµСЂС„РµР№СЃР° РЅРµС‚).
- [x] **Step 3: Implement wiring** вЂ” С‚РѕС‡РµС‡РЅРѕ РїРѕ РїРёРЅ-РєРѕРґР°Рј:
  1. `ReconcileReason` + `StuckDialWatchdog` (РїРѕСЃР»Рµ `ZapretConfigurationChanged` :68).
  2. `IRouterRuntime`: `event Action<int>? StuckDialRecovery { add { } remove { } }` Рё `void NotifyWatchdogReconcileCompleted() { }` (default no-op, РѕР±СЂР°Р·С†РѕРј :13/:16).
  3. RouterService: РїРѕР»Рµ + СЃРѕР±С‹С‚РёРµ + РјРµС‚РѕРґ + С…СѓРє РІ `core.Line +=` (РїРёРЅ-Р±Р»РѕРє Interfaces) вЂ” С…СѓРє Р”РћР›Р–Р•Рќ Р±С‹С‚СЊ РґРѕ `routingTrace?.Capture` (trace РЅРµ РіР»РѕС‚Р°РµС‚ СЃС‚СЂРѕРєРё).
  4. RuntimeCoordinator: wiring СЃРѕР±С‹С‚РёСЏ РІ РєРѕРЅСЃС‚СЂСѓРєС‚РѕСЂРµ (СЂСЏРґРѕРј СЃ :139-140) + `RouterRuntime.NotifyWatchdogReconcileCompleted();` РІ finally :535 РїРѕСЃР»Рµ lock-Р±Р»РѕРєР°.
- [x] **Step 4: Build + run watchdog tests** вЂ” `dotnet build NetCat.sln` (Expected: 0 errors) + `dotnet test --filter "FullyQualifiedName~StuckDialWatchdogTests"` (Expected: 16 PASSED).
- [x] **Step 5: Commit**

```bash
git add src/NetCat.Core/RuntimeOrchestration.cs src/NetCat.Network/RuntimeInterfaces.cs src/NetCat.Network/RouterService.cs src/NetCat.Network/RuntimeCoordinator.cs tests/NetCat.Tests/StuckDialWatchdogTests.cs
git commit -m "feat: watchdog wiring вЂ” core.Line в†’ StuckDialWatchdog в†’ RequestReconcile(StuckDialWatchdog)"
```

---

### Task 4: Р’РµСЂРёС„РёРєР°С†РёСЏ вЂ” РїРѕР»РЅС‹Р№ РїСЂРѕРіРѕРЅ + smoke

**Files:** вЂ” (Р±РµР· РїСЂР°РІРѕРє РєРѕРґР°; С„РёРєСЃ вЂ” С‚РѕР»СЊРєРѕ РµСЃР»Рё РїСЂРѕРіРѕРЅ РЅР°Р№РґС‘С‚ СЂРµРіСЂРµСЃСЃРёСЋ)

- [x] **Step 1: РџРѕР»РЅС‹Р№ РїСЂРѕРіРѕРЅ** вЂ” `Move-Item global.json global.json.bak; $env:DOTNET_ROLL_FORWARD='LatestMajor'; dotnet test NetCat.sln --nologo -v minimal *> phtest_full13.out` в†’ Expected: **РІСЃС‘ Р·РµР»С‘РЅРѕРµ** (Р±Р°Р·Р° 2074/2075 Debug + 16 РЅРѕРІС‹С… = ~2090; РµРґРёРЅРёС‡РЅС‹Р№ load-flake РґРѕРїСѓСЃС‚РёРј РІ СЌС‚РѕРј СЃРµРјРµР№СЃС‚РІРµ вЂ” РїСЂРё С„Р»Р°РєРµ РѕРґРёРЅ isolated-РїРµСЂРµР·Р°РїСѓСЃРє, РєР°Рє РІ full12).
- [x] **Step 2: Smoke РЅР° Р¶РёРІРѕРј РёРЅСЃС‚Р°РЅСЃРµ** вЂ” РїРѕР»СЊР·РѕРІР°С‚РµР»СЊСЃРєРёР№ NetCat 60968 СѓР¶Рµ СЂР°Р±РѕС‚Р°РµС‚ СЃ watchdog (РµСЃР»Рё РїРµСЂРµСЃРѕР±СЂР°РЅ) РР›Р: РґРѕР¶РґР°С‚СЊСЃСЏ СЃР»РµРґСѓСЋС‰РµР№ РІРѕР»РЅС‹ Рё РїСЂРѕРІРµСЂРёС‚СЊ РІ diagnostic.log СЃС‚СЂРѕРєСѓ `WATCHDOG_STUCK_DIAL action=reconfigure` + `RECONCILE gen=N trigger=StuckDialWatchdog` РІ С‚РµС‡РµРЅРёРµ в‰¤1 РјРёРЅ РїРѕСЃР»Рµ РІРѕР»РЅС‹ в‰Ґ40/60СЃ. Р•СЃР»Рё РІРѕР»РЅС‹ РЅРµ СЃР»СѓС‡РёР»РѕСЃСЊ Р·Р° 30 РјРёРЅ вЂ” Р·Р°С„РёРєСЃРёСЂРѕРІР°С‚СЊ РІ РѕС‚С‡С‘С‚Рµ (С„РѕРЅ СЃРїРѕРєРѕР№РЅС‹Р№ вЂ” С„РёРєСЃ РЅРµ РїСЂРѕРІРµСЂСЏР»СЃСЏ Р¶РёРІСЊС‘Рј).
- [x] **Step 3: Restore global.json** + РѕС‚С‡С‘С‚ РїРѕР»СЊР·РѕРІР°С‚РµР»СЋ (С‡С‚Рѕ РїСЂРёРјРµРЅРµРЅРѕ, С‚Р°Р№РјРёРЅРіРё, РєР°Рє С‡РёС‚Р°С‚СЊ Р»РѕРі).

## Р§С‚Рѕ РѕСЃС‚Р°Р»РѕСЃСЊ Р±РёР»РґРµСЂСѓ (РІРЅРµ РїР»Р°РЅР°)

- РћС‚РѕР±СЂР°Р¶РµРЅРёРµ СЃС‚Р°С‚СѓСЃР° watchdog РІ UI-РїР°РЅРµР»Рё (СЃРІРѕР№СЃС‚РІРѕ `Stopped`/`Strikes` РіРѕС‚РѕРІРѕ; Р±РёРЅРґРёРЅРі MainViewModel вЂ” РѕС‚РґРµР»СЊРЅР°СЏ РјРёРєСЂРѕ-Р·Р°РґР°С‡Р°).
- Р­РєСЃРїРµСЂРёРјРµРЅС‚ A (СѓСЂРµР·Р°РЅРёРµ РёСЃРєР»СЋС‡РµРЅРёР№ Hyper-V/WinNAT) вЂ” РјРµС‚СЂРёРєР° В«РІСЃРїР»РµСЃРєРё/С‡Р°СЃ РґРѕ Рё РїРѕСЃР»РµВ», РёР· СЃРїРµРєР°.
- Р’Р°СЂРёР°РЅС‚ C (UDP РјРёРјРѕ loopback-С…РѕРїР°) вЂ” РѕС‚Р»РѕР¶РµРЅ Р°СЂС…РёС‚РµРєС‚СѓСЂРЅРѕ.
