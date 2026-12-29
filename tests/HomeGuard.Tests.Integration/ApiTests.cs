using HomeGuard.Application;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using HomeGuard.Domain.Entities;
using HomeGuard.Domain.Enums;
using HomeGuard.Infrastructure.Notifications;
using HomeGuard.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HomeGuard.Tests.Integration;

public sealed class ApiTests
{
    [Fact]
    public async Task Passkey_registers_the_first_user_signs_in_again_and_closes_registration()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = new ApiFactory();
        using var passkey = new SoftwareAuthenticator("homeguard.test", ApiFactory.Origin);

        using var browser = api.NewBrowser();
        using var rival = api.NewBrowser();
        using var rivalPasskey = new SoftwareAuthenticator("homeguard.test", ApiFactory.Origin);
        var rivalOptions = await PostAsync(rival, "register/options", Names, HttpStatusCode.OK, ct);

        var options = await PostAsync(browser, "register/options", Names, HttpStatusCode.OK, ct);

        // What navigator.credentials.create() understands; anything else it skips or refuses.
        var es256 = options.GetProperty("pubKeyCredParams").EnumerateArray()
            .Single(p => p.GetProperty("alg").GetInt32() == -7);
        es256.GetProperty("type").GetString().Should().Be("public-key");
        options.GetProperty("authenticatorSelection").GetProperty("residentKey").GetString().Should().Be("required");

        var user = await PostAsync(browser, "register/complete", passkey.Register(options), HttpStatusCode.OK, ct);

        // Started before the first user existed, finished after.
        await PostAsync(rival, "register/complete", rivalPasskey.Register(rivalOptions), HttpStatusCode.Forbidden, ct);

        using var later = api.NewBrowser();
        var challenge = await PostAsync(later, "login/options", null, HttpStatusCode.OK, ct);
        await PostAsync(later, "login/complete", passkey.SignIn(challenge), HttpStatusCode.OK, ct);

        var me = await later.GetFromJsonAsync<JsonElement>("/api/auth/me", ct);
        me.GetProperty("id").GetGuid().Should().Be(user.GetProperty("id").GetGuid());

        // A device subscribed to push belongs to the person signed in on it.
        using var subscribed = await later.PostAsJsonAsync("/api/notifications/subscribe",
            new { endpoint = "https://push.test/1", p256dh = "k", auth = "a" }, ct);
        subscribed.StatusCode.Should().Be(HttpStatusCode.Created);

        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<HomeGuardDbContext>()
            .Set<PushSubscriptionEntity>().Single().UserId.Should().Be(user.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Calendar_feed_is_icalendar_with_all_day_events()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = new ApiFactory();
        var due = HomeClock.Today.AddDays(5);

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HomeGuardDbContext>();
            var car = Equipment.Create("Car", EquipmentCategory.Vehicle, due.AddYears(-1));
            db.Add(car);
            db.Add(ServiceRecord.Create(car.Id, "Oil", due, ServiceStatus.Planned));
            await db.SaveChangesAsync(ct);
        }

        using var client = api.NewBrowser();
        var feed = await client.GetStringAsync($"/api/calendar/{ApiFactory.FeedToken}/feed.ics", ct);

        feed.Should().StartWith("BEGIN:VCALENDAR");
        feed.Should().Contain("SUMMARY:Service due: Oil (Car)");
        feed.Should().Contain($"DTSTART;VALUE=DATE:{due:yyyyMMdd}");
        feed.Should().Contain($"DTEND;VALUE=DATE:{due.AddDays(1):yyyyMMdd}");

        (await client.GetAsync("/api/calendar/guess/feed.ics", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/api/calendar/feed-path", ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static object Names => new { displayName = "Anna", deviceName = "Phone" };

    private static async Task<JsonElement> PostAsync(
        HttpClient client, string path, object? body, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync($"/api/auth/{path}", body, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected, "{0} answered {1}", path, text);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }
}
