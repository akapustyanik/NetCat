using System.Net;
using NetCat.Core;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

// Phase 3 Task 3 — Telegram preflight (plan Task 3 Step 1; design §5.3/§7.6).
// TelegramWsPort is a fixed listen port (1443) with the same blind spot as SocksPort:
// WinNAT/HNS reservations have no owning PID, so the Owner-table check alone misses them.
// NO reallocation here (CALL C7 — tg://-link stability): a clear, actionable error instead.
public sealed class TelegramPortPreflightTests
{
    // §7.6: forbidden port (probe→false) → IOException BEFORE the process starts,
    // exact user-facing contract, live port value in the message (diagnostics-consistency,
    // Review Focus #4), no telegram.json written.
    [Fact]
    public async Task ForbiddenPort_ThrowsIOException_BeforeProcessStart()
    {
        var root = RoutingTests.TestArtifacts("t-tg-preflight-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var service = new TelegramService(RoutingTests.ModuleRoot, root) { BindableProbe = _ => false };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        int port = TestSockets.SafePort();
        try
        {
            var ex = await Assert.ThrowsAsync<IOException>(() =>
                service.StartAsync(new AppSettings { TelegramWsPort = port, TelegramWsSecret = new string('0', 32) }, deadline.Token));
            Assert.Contains($"Порт Telegram {port} зарезервирован системой или запрещён (Winsock 10013). Укажите другой порт WS proxy в настройках.", ex.Message);
            Assert.False(service.Running);   // the process never started
            Assert.False(File.Exists(Path.Combine(root, "telegram.json"))); // no config written
        }
        finally
        {
            await service.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    // Ordering regression: the EXISTING owner check runs first — a port actually held by
    // another process must still produce the classic «занят» message (probe not consulted).
    [Fact]
    public async Task OwnerCheckStillFirst_HeldPort_ThrowsOccupiedMessage()
    {
        using var held = TestSockets.CreateSafeListener();
        int heldPort = ((IPEndPoint)held.LocalEndpoint!).Port;
        var root = RoutingTests.TestArtifacts("t-tg-held-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using var service = new TelegramService(RoutingTests.ModuleRoot, root) { BindableProbe = _ => true };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var ex = await Assert.ThrowsAsync<IOException>(() =>
                service.StartAsync(new AppSettings { TelegramWsPort = heldPort, TelegramWsSecret = new string('0', 32) }, deadline.Token));
            Assert.Contains($"Порт Telegram {heldPort} занят.", ex.Message);
            Assert.DoesNotContain("зарезервирован системой", ex.Message);
            Assert.False(service.Running);
        }
        finally
        {
            await service.StopAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
