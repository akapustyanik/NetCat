using System.Net;
using System.Security.Authentication;
using NetCat.Core;
using NetCat.Engine;
using NetCat.Network;
using Xunit;

namespace NetCat.Tests;

public sealed class SubscriptionAcceptanceTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(reply(request));
    }

    [Fact]
    public void AllExcludedSummary_ShowsExplanatoryMessage()
    {
        var settings = new AppSettings();
        var subId = Guid.NewGuid();
        var sub = new Subscription { Id = subId, Name = "Test Sub", Url = "https://sub.example/feed" };
        settings.Subscriptions.Add(sub);

        var profile = new Profile { Id = Guid.NewGuid(), Name = "Profile 1", Host = "vpn1.example", Port = 443, SubscriptionId = subId, SubscriptionItemId = "manifest:p1" };
        settings.Profiles.Add(profile);

        // Exclude the profile
        SubscriptionMerge.ExcludeProfile(settings, profile);
        Assert.Single(sub.ExcludedProfileKeys);

        // Apply same document
        var doc = new ImportResult([new Profile { Name = "Profile 1", Host = "vpn1.example", Port = 443, SubscriptionItemId = "manifest:p1" }], []);
        var result = SubscriptionMerge.Apply(settings, subId, doc);

        Assert.True(result.AllExcluded);
        Assert.Equal(0, result.Added);
        Assert.Equal(1, result.Excluded);
        var summary = result.Summary(1);
        Assert.Contains("Все профили скрыты правилом исключения", summary);
        Assert.Contains("Восстановите скрытые профили", summary);
    }

    [Fact]
    public void ClearExclusions_AllowsProfileRestoration()
    {
        var settings = new AppSettings();
        var subId = Guid.NewGuid();
        var sub = new Subscription { Id = subId, Name = "Test Sub", Url = "https://sub.example/feed" };
        settings.Subscriptions.Add(sub);

        var profile = new Profile { Id = Guid.NewGuid(), Name = "Profile 1", Host = "vpn1.example", Port = 443, SubscriptionId = subId, SubscriptionItemId = "manifest:p1" };
        settings.Profiles.Add(profile);

        // Exclude the profile and remove from profiles list (like DeleteProfileAsync does)
        SubscriptionMerge.ExcludeProfile(settings, profile);
        settings.Profiles.Remove(profile);
        Assert.Equal(1, SubscriptionMerge.CountExcluded(settings, subId));

        // Clear exclusions
        SubscriptionMerge.ClearExclusions(settings, subId);
        Assert.Equal(0, SubscriptionMerge.CountExcluded(settings, subId));

        // Re-apply document with restoreExclusions = true
        var doc = new ImportResult([new Profile { Name = "Profile 1", Host = "vpn1.example", Port = 443, SubscriptionItemId = "manifest:p1" }], []);
        var result = SubscriptionMerge.Apply(settings, subId, doc, restoreExclusions: true);

        Assert.False(result.AllExcluded);
        Assert.Equal(1, result.Added);
        Assert.Equal(0, result.Excluded);
    }

    [Fact]
    public void ImportWithRestoreExclusions_ClearsExclusionsOnExistingSubscription()
    {
        var settings = new AppSettings();
        var sub = new Subscription { Name = "Sub 1", Url = "https://sub.example/feed" };
        settings.Subscriptions.Add(sub);

        var p = new Profile { Name = "P1", Host = "srv.com", Port = 1000, SubscriptionId = sub.Id, SubscriptionItemId = "manifest:item1" };
        SubscriptionMerge.ExcludeProfile(settings, p);
        Assert.Single(sub.ExcludedProfileKeys);

        var incoming = new[] { new Profile { Name = "P1", Host = "srv.com", Port = 1000, SubscriptionItemId = "manifest:item1" } };

        // Normal import without restore -> 0 added, 1 excluded
        var res1 = SubscriptionMerge.Import(settings, sub, incoming, restoreExclusions: false);
        Assert.Empty(res1.Profiles);

        // Import with restore -> 1 added
        var res2 = SubscriptionMerge.Import(settings, sub, incoming, restoreExclusions: true);
        Assert.Single(res2.Profiles);
        Assert.Empty(res2.Subscriptions.Single(s => s.Id == sub.Id).ExcludedProfileKeys);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, SubscriptionErrorKind.Http, "HTTP 401: требуется авторизация")]
    [InlineData(HttpStatusCode.Forbidden, SubscriptionErrorKind.Http, "HTTP 403: доступ к подписке запрещён сервером")]
    [InlineData(HttpStatusCode.NotFound, SubscriptionErrorKind.Http, "HTTP 404: подписка не найдена")]
    [InlineData((HttpStatusCode)429, SubscriptionErrorKind.Http, "HTTP 429: превышен лимит запросов")]
    [InlineData(HttpStatusCode.BadGateway, SubscriptionErrorKind.Http, "HTTP 502: ошибка на стороне сервера")]
    [InlineData(HttpStatusCode.ServiceUnavailable, SubscriptionErrorKind.Http, "HTTP 503: ошибка на стороне сервера")]
    public async Task SubscriptionClient_ClassifiesHttpStatusErrors(HttpStatusCode status, SubscriptionErrorKind expectedKind, string expectedText)
    {
        var client = new SubscriptionClient
        {
            Resolve = (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }),
            CreateHandler = (_, _) => new Handler(_ => new HttpResponseMessage(status))
        };

        var ex = await Assert.ThrowsAsync<SubscriptionReadException>(() =>
            client.ReadAsync("https://subscription.example/list?token=secret123&pass=confidential", false, default));

        Assert.Equal(expectedKind, ex.Kind);
        Assert.Equal(status, ex.StatusCode);
        Assert.Contains(expectedText, ex.SafeMessage);
        // Crucial security check: Token or query parameters must NOT be present in SafeMessage or Message
        Assert.DoesNotContain("secret123", ex.SafeMessage);
        Assert.DoesNotContain("confidential", ex.SafeMessage);
    }

    [Fact]
    public async Task SubscriptionClient_ClassifiesDnsFailure()
    {
        var client = new SubscriptionClient
        {
            Resolve = (_, _) => throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound)
        };

        var ex = await Assert.ThrowsAsync<SubscriptionReadException>(() =>
            client.ReadAsync("https://nonexistent-host.example/list?token=privateKey", false, default));

        Assert.Equal(SubscriptionErrorKind.Dns, ex.Kind);
        Assert.Contains("DNS: не удалось разрешить имя", ex.SafeMessage);
        Assert.DoesNotContain("privateKey", ex.SafeMessage);
    }

    [Fact]
    public async Task SubscriptionClient_ClassifiesTlsFailure()
    {
        var client = new SubscriptionClient
        {
            Resolve = (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }),
            CreateHandler = (_, _) => new Handler(_ => throw new HttpRequestException("Handshake failed", new AuthenticationException("Untrusted root")))
        };

        var ex = await Assert.ThrowsAsync<SubscriptionReadException>(() =>
            client.ReadAsync("https://subscription.example/list?token=supersecret", false, default));

        Assert.Equal(SubscriptionErrorKind.Tls, ex.Kind);
        Assert.Contains("TLS: ошибка проверки сертификата", ex.SafeMessage);
        Assert.DoesNotContain("supersecret", ex.SafeMessage);
    }

    [Fact]
    public async Task SubscriptionClient_ClassifiesEmptyDocument()
    {
        var client = new SubscriptionClient
        {
            Resolve = (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }),
            CreateHandler = (_, _) => new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("   ") })
        };

        var ex = await Assert.ThrowsAsync<SubscriptionReadException>(() =>
            client.ReadAsync("https://subscription.example/list", false, default));

        Assert.Equal(SubscriptionErrorKind.EmptyDocument, ex.Kind);
        Assert.Contains("пустой ответ", ex.SafeMessage);
    }

    [Fact]
    public async Task SubscriptionClient_ClassifiesContentTooLarge()
    {
        var client = new SubscriptionClient
        {
            Resolve = (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }),
            CreateHandler = (_, _) => new Handler(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("large content")
                };
                response.Content.Headers.ContentLength = 9 * 1024 * 1024; // 9 MB
                return response;
            })
        };

        var ex = await Assert.ThrowsAsync<SubscriptionReadException>(() =>
            client.ReadAsync("https://subscription.example/list", false, default));

        Assert.Equal(SubscriptionErrorKind.ContentTooLarge, ex.Kind);
        Assert.Contains("8 МБ", ex.SafeMessage);
    }

    [Fact]
    public void SubscriptionScheduler_CalculatesExponentialBackoffCorrectly()
    {
        Assert.Equal(15, SubscriptionScheduler.BackoffMinutes(0));
        Assert.Equal(15, SubscriptionScheduler.BackoffMinutes(1));
        Assert.Equal(30, SubscriptionScheduler.BackoffMinutes(2));
        Assert.Equal(60, SubscriptionScheduler.BackoffMinutes(3));
        Assert.Equal(120, SubscriptionScheduler.BackoffMinutes(4));
        Assert.Equal(240, SubscriptionScheduler.BackoffMinutes(5));
        Assert.Equal(240, SubscriptionScheduler.BackoffMinutes(10));
    }

    [Fact]
    public async Task SubscriptionScheduler_UsesExponentialBackoffOnFailures()
    {
        var subId = Guid.NewGuid();
        var sub = new Subscription { Id = subId, Name = "Auto Sub", Url = "https://sub.example/list", UpdateHours = 1, UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2) };
        var subs = new List<Subscription> { sub };

        int callCount = 0;
        var now = DateTimeOffset.UtcNow;
        var errors = new List<string>();

        var scheduler = new SubscriptionScheduler(
            () => subs,
            (_, _) =>
            {
                callCount++;
                throw new SubscriptionReadException(SubscriptionErrorKind.Http, "HTTP 403: доступ к подписке запрещён сервером.", HttpStatusCode.Forbidden);
            },
            () => true,
            (_, msg) => errors.Add(msg))
        {
            Now = () => now
        };

        // 1st tick: fails -> backoff 15 min
        await scheduler.TickAsync(CancellationToken.None);
        Assert.Equal(1, callCount);
        Assert.Single(errors);
        Assert.Contains("повтор через 15 мин", errors[0]);
        Assert.Equal(1, scheduler.GetFailureCount(subId));

        // Advance 10 min -> should skip because 10 < 15
        now = now.AddMinutes(10);
        await scheduler.TickAsync(CancellationToken.None);
        Assert.Equal(1, callCount);

        // Advance another 6 min (total 16 min > 15) -> 2nd tick: fails -> backoff 30 min
        now = now.AddMinutes(6);
        await scheduler.TickAsync(CancellationToken.None);
        Assert.Equal(2, callCount);
        Assert.Equal(2, errors.Count);
        Assert.Contains("повтор через 30 мин", errors[1]);
        Assert.Equal(2, scheduler.GetFailureCount(subId));

        // Advance 25 min -> should skip because 25 < 30
        now = now.AddMinutes(25);
        await scheduler.TickAsync(CancellationToken.None);
        Assert.Equal(2, callCount);

        // Advance 10 min (total 35 min > 30) -> 3rd tick: fails -> backoff 60 min
        now = now.AddMinutes(10);
        await scheduler.TickAsync(CancellationToken.None);
        Assert.Equal(3, callCount);
        Assert.Equal(3, errors.Count);
        Assert.Contains("повтор через 60 мин", errors[2]);
        Assert.Equal(3, scheduler.GetFailureCount(subId));
    }

    [Fact]
    public void SettingsMigration_105PreservesExcludedProfileKeys()
    {
        var json = """
        {
            "ProfileFormatVersion": 0,
            "Subscriptions": [
                {
                    "Id": "11111111-1111-1111-1111-111111111111",
                    "Name": "Legacy Sub 1.0.5",
                    "Url": "https://example.com/sub",
                    "UpdateHours": 12,
                    "ExcludedProfileKeys": [
                        "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
                    ]
                }
            ],
            "Profiles": []
        }
        """;

        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(settings);
        SettingsValidation.Validate(settings);

        var sub = Assert.Single(settings.Subscriptions);
        Assert.Single(sub.ExcludedProfileKeys);
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", sub.ExcludedProfileKeys[0]);
        Assert.Equal(1, SubscriptionMerge.CountExcluded(settings, sub.Id));

        // Verify restoration clears exclusion cleanly
        SubscriptionMerge.ClearExclusions(settings, sub.Id);
        Assert.Empty(sub.ExcludedProfileKeys);
        Assert.Equal(0, SubscriptionMerge.CountExcluded(settings, sub.Id));
    }
}
