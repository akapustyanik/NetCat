using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Task 16 — NET-4a + NET-4b: конечный автомат OpenVpnRetryController.
// NET-4b: RecordSuccess не сбрасывал manualAttempt — один успешный ручной
// retry отключал расписание 5/15/60 для всех последующих разрывов (утечка
// флага до смены ключа/Cancel/вкл-выкл). NET-4a: исчерпание бюджета
// оставляло липкое WaitingForRelevantChange без срока — «сервер поднялся
// сам собой» был единственным не наблюдаемым триггером восстановления;
// теперь исчерпание оставляет медленный срок повторной проверки.
// Паттерны: ReviewFixesTask4/8/10/11/12Tests + OpenVpnBehaviorFixture.
public sealed class ReviewFixesTask16Tests
{
    private static readonly OpenVpnRetryKey Key = new(Guid.NewGuid(), 1, 10, 1, 1);
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    // (4b) Успех ручного Attempt потребляет грант: следующий транзиентный
    // отказ получает обычное расписание backoff (5 с), а не липкое
    // WaitingForRelevantChange.
    [Fact]
    public void ManualSuccessResetsManualAttemptNextFailureGetsNormalBackoff()
    {
        var controller = new OpenVpnRetryController();
        controller.RecordAttemptStarted(Key, T0);
        controller.RecordFailure(Key, OpenVpnFailureClass.TransientNetwork, "Connection reset", T0);
        Assert.Equal(OpenVpnRetryState.RetryScheduled, controller.State);

        controller.GrantManualRetry(Key);
        controller.RecordAttemptStarted(Key, T0);
        controller.RecordSuccess(Key);
        Assert.Equal(OpenVpnRetryState.Connected, controller.State);

        // Разрыв после успеха: новая попытка, снова транзиентный отказ.
        controller.RecordAttemptStarted(Key, T0.AddMinutes(10));
        controller.RecordFailure(Key, OpenVpnFailureClass.TransientNetwork, "Connection reset", T0.AddMinutes(10));

        Assert.Equal(OpenVpnRetryState.RetryScheduled, controller.State);
        Assert.Equal(T0.AddMinutes(10).AddSeconds(5), controller.NextAttemptAt);
        Assert.Equal(1, controller.AttemptCount);
    }

    // (4b) Восстановленный бюджет: после ручного успеха последующие отказы
    // потребляют полный бюджет 5/15/60; четвёртый отказ исчерпывает его
    // сроком повторной проверки (4a), а не мгновенной липкостью.
    [Fact]
    public void ManualSuccessRestoresFullRetryBudget()
    {
        var controller = new OpenVpnRetryController();
        controller.GrantManualRetry(Key);
        controller.RecordAttemptStarted(Key, T0);
        controller.RecordSuccess(Key);

        var now = T0;
        foreach (var delay in new[] { TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60) })
        {
            controller.RecordAttemptStarted(Key, now);
            controller.RecordFailure(Key, OpenVpnFailureClass.TransientNetwork, "Connection reset", now);
            Assert.Equal(OpenVpnRetryState.RetryScheduled, controller.State);
            Assert.Equal(now.Add(delay), controller.NextAttemptAt);
            now = now.Add(delay);
        }

        controller.RecordAttemptStarted(Key, now);
        controller.RecordFailure(Key, OpenVpnFailureClass.TransientNetwork, "Connection reset", now);
        Assert.Equal(OpenVpnRetryState.WaitingForRelevantChange, controller.State);
        // (4a) Исчерпание оставляет срок повторной проверки, а не вечный сон.
        Assert.Equal(now.Add(OpenVpnRetryController.DefaultExhaustedRecheckDelay), controller.NextAttemptAt);
        Assert.False(controller.CanAttempt(Key, now, ReconcileReason.OpenVpnStateChanged));
        Assert.True(controller.CanAttempt(Key, now.Add(OpenVpnRetryController.DefaultExhaustedRecheckDelay), ReconcileReason.OpenVpnStateChanged));
    }

    // (4a) Срок повторной проверки: до исчерпания расписание 5/15/60; после
    // исчерпания — WaitingForRelevantChange со сроком. CanAttempt до срока
    // ложен, после срока истинен (триггер «сервер вернулся сам собой»).
    // Ручной retry по-прежнему приоритетнее: одноразовый шанс → липкое
    // ожидание без срока.
    [Fact]
    public void ExhaustedBudgetLeavesRecheckDeadline()
    {
        var controller = new OpenVpnRetryController();
        var now = T0;
        foreach (var delay in new[] { TimeSpan.Zero, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(60) })
        {
            now = now.Add(delay);
            controller.RecordAttemptStarted(Key, now);
            controller.RecordFailure(Key, OpenVpnFailureClass.TransientNetwork, "Connection reset", now);
        }
        Assert.Equal(OpenVpnRetryState.WaitingForRelevantChange, controller.State);
        Assert.Equal(now.Add(OpenVpnRetryController.DefaultExhaustedRecheckDelay), controller.NextAttemptAt);
        Assert.False(controller.CanAttempt(Key, now, ReconcileReason.OpenVpnStateChanged));
        Assert.True(controller.CanAttempt(Key, now.Add(OpenVpnRetryController.DefaultExhaustedRecheckDelay), ReconcileReason.OpenVpnStateChanged));

        // Ручной retry важнее recheck-срока: одноразовый шанс, затем липкое
        // ожидание без срока (прежняя семантика GrantManualRetry сохранена).
        controller.GrantManualRetry(Key);
        controller.RecordAttemptStarted(Key, now);
        controller.RecordFailure(Key, OpenVpnFailureClass.TransientNetwork, "Connection reset", now);
        Assert.Equal(OpenVpnRetryState.WaitingForRelevantChange, controller.State);
        Assert.Null(controller.NextAttemptAt);
    }

    // (4b end-to-end) Сценарий NET-4b «как опровергнуть»: отказ → ручной
    // retry (успех) → смерть процесса → отказ. До фикса manualAttempt тек
    // дальше и разрыв получал мгновенный WaitingForRelevantChange; после
    // фикса — обычный backoff и автоматический повтор без ManualRetry.
    [Fact]
    public async Task ManualRetrySuccessThenDisconnectGetsAutomaticBackoff()
    {
        using var f = new OpenVpnBehaviorFixture();
        f.Fail("Connection reset");
        await f.Pass();
        f.OpenVpn.Attempt = null;
        await f.Pass(ReconcileReason.ManualRetry);
        Assert.Equal(OpenVpnRetryState.Connected, f.Coordinator.OpenVpnRetryController.State);
        Assert.Equal(2, f.OpenVpn.Starts);

        f.Fail("Connection reset");
        f.OpenVpn.Exit();
        await f.Storm(3);
        Assert.Equal(OpenVpnRetryState.RetryScheduled, f.Coordinator.OpenVpnRetryController.State);
        Assert.NotNull(f.Coordinator.OpenVpnRetryController.NextAttemptAt);

        f.Clock.Advance(TimeSpan.FromSeconds(5));
        await f.Pass();
        Assert.Equal(4, f.OpenVpn.Starts);
    }

    // (4a end-to-end) Сценарий NET-4a «как опровергнуть»: OpenVPN при мёртвом
    // сервере → бюджет исчерпан (5+15+60) → сервер поднялся, ничего не
    // трогая. Срок повторной проверки пробуждает контроллер: попытка 5
    // успешна, состояние возвращается в Connected.
    [Fact]
    public async Task ExhaustedBudgetRecheckObservesServerReturn()
    {
        using var f = new OpenVpnBehaviorFixture();
        f.Fail("Connection reset");
        foreach (var seconds in new[] { 5, 15, 60 })
        {
            await f.Pass();
            f.Clock.Advance(TimeSpan.FromSeconds(seconds));
        }
        await f.Pass();
        Assert.Equal(4, f.OpenVpn.Starts);
        Assert.Equal(OpenVpnRetryState.WaitingForRelevantChange, f.Coordinator.OpenVpnRetryController.State);
        Assert.NotNull(f.Coordinator.OpenVpnRetryController.NextAttemptAt);

        f.OpenVpn.Attempt = null;
        f.Clock.Advance(OpenVpnRetryController.DefaultExhaustedRecheckDelay);
        await f.Pass();
        Assert.Equal(5, f.OpenVpn.Starts);
        Assert.Equal(OpenVpnRetryState.Connected, f.Coordinator.OpenVpnRetryController.State);
    }
}