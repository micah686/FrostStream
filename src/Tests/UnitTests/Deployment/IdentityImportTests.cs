using System.Security.Claims;
using DataBridge.Data;
using DataBridge.Messaging;
using DataBridge.Persistence;
using DataBridge.Persistence.Postgres;
using FrostStream.ApplicationContracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NodaTime;
using Npgsql;
using NSubstitute;
using Shared.Messaging;
using Shared.Secrets;
using Shouldly;
using UnitTests.Storage;
using WebAPI.Auth;

namespace UnitTests.Deployment;

public sealed class IdentityImportTests
{
    private static IdentityResolver Resolver(IMessageBus bus, string issuer) =>
        new(bus, Options.Create(new FrostStreamAuthOptions { Authority = issuer }));

    [Test]
    public async Task No_response_never_falls_back_to_the_external_subject()
    {
        var client = Resolver(Substitute.For<IMessageBus>(), "https://example.test/");
        await Should.ThrowAsync<InvalidOperationException>(() => client.ResolveAsync("raw", default));
        await Should.ThrowAsync<InvalidOperationException>(() => client.ReverseAsync("local", default));
    }

    [Test]
    public void Display_claims_and_foreign_issuers_are_never_binding_keys()
    {
        var bus = Substitute.For<IMessageBus>();
        var client = Resolver(bus, "https://example.test/");
        var identity = new ClaimsIdentity([new Claim("iss", "https://example.test/"),
            new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.NameIdentifier, "owner"),
            new Claim("email", "owner@example.test")], "test");
        Should.Throw<InvalidOperationException>(() => { _ = client.ResolveSignInAsync(identity, default); });
        identity.AddClaim(new Claim("sub", "raw"));
        Should.Throw<InvalidOperationException>(() =>
        {
            _ = Resolver(bus, "https://EXAMPLE.test/").ResolveSignInAsync(identity, default);
        });
        bus.ReceivedCalls().ShouldBeEmpty();
    }

    // Run by src/tooling/rauthy/check_import.py on its disposable PostgreSQL and OpenBao.
    [Test]
    public async Task Verify_import_fixture()
    {
        if (Environment.GetEnvironmentVariable("FS_IMPORT_TEST_PHASE") is not { } phase) return;
        var services = new ServiceCollection();
        services.AddPostgresPersistence(Environment.GetEnvironmentVariable("FS_IMPORT_TEST_DB")!);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var source = provider.GetRequiredService<NpgsqlDataSource>();
        new PostgresSchemaInitializer(source).Initialize();
        var bus = new FakeMessageBus();
        var factory = provider.GetRequiredService<IServiceScopeFactory>();
        var clock = SystemClock.Instance;
        using var identities = new IdentityConsumerService(bus, source, NullLogger<IdentityConsumerService>.Instance);
        using var sessions = new UserSessionConsumerService(bus, factory, clock, NullLogger<UserSessionConsumerService>.Instance);
        using var cookies = new CookieProfileConsumerService(bus, factory, clock, NullLogger<CookieProfileConsumerService>.Instance);
        using var preferences = new NotificationPreferencesConsumerService(bus, factory,
            Substitute.For<INotificationDispatcher>(), clock, NullLogger<NotificationPreferencesConsumerService>.Instance);
        using var watch = new WatchStateConsumerService(bus, new ApplicationDatabase(new PostgresConnectionFactory(source)),
            clock, NullLogger<WatchStateConsumerService>.Instance);
        SubscriptionBackgroundService[] handlers = [identities, sessions, cookies, preferences, watch];
        foreach (var handler in handlers)
        {
            await handler.StartAsync(default);
            await handler.RegistrationCompleted;
        }

        var issuer = Environment.GetEnvironmentVariable("RAUTHY_AUTHORITY")!;
        var resolver = Resolver(bus, issuer);
        Task<string> SignIn(string raw) => resolver.ResolveSignInAsync(
            new ClaimsIdentity([new Claim("iss", issuer), new Claim("sub", raw)], "test"), default);
        if (phase == "fresh")
        {
            var grant = await resolver.ResolveAsync("Case", default);
            Guid.Parse(grant).ShouldNotBe(Guid.Empty);
            (await resolver.ReverseAsync(grant, default)).ShouldBe("Case");
            (await resolver.ResolveAsync("case", default)).ShouldNotBe(grant);
            (await Resolver(bus, issuer + "X").ResolveAsync("Case", default)).ShouldNotBe(grant);
            await Should.ThrowAsync<InvalidOperationException>(() => resolver.ResolveAsync(" ", default));
            var signIns = await Task.WhenAll(Enumerable.Range(0, 16).Select(async _ =>
            {
                var sub = await SignIn("new");
                var user = await bus.InvokeAsync<UserSessionUpsertRequestMessage, UserSessionUpsertResponseMessage>(
                    UserSessionSubjects.Upsert, new() { Subject = sub, DisplayName = "Same name" });
                user!.Success.ShouldBeTrue();
                return (sub, user.UserId);
            }));
            var winner = signIns.Distinct().ShouldHaveSingleItem();
            winner.UserId.ShouldNotBe(Guid.Parse(winner.sub));
            (await SignIn("Case")).ShouldBe(grant);
        }
        else
        {
            var db = scope.ServiceProvider.GetRequiredService<DataBridgeDbContext>();
            var vault = new OpenBaoSecretStore(Options.Create(new OpenBaoOptions
            {
                Address = Environment.GetEnvironmentVariable("FS_IMPORT_TEST_BAO")!,
                Token = Environment.GetEnvironmentVariable("FS_IMPORT_TEST_TOKEN")
            }));
            string[] owners = Environment.GetEnvironmentVariable("FS_IMPORT_TEST_OWNERS")!.Split(',');
            var external = Environment.GetEnvironmentVariable("FS_IMPORT_TEST_IDS")!.Split(',');
            if (phase == "after")
            {
                await Should.ThrowAsync<InvalidOperationException>(() => resolver.ResolveAsync("unknown", default));
                await Should.ThrowAsync<InvalidOperationException>(() => resolver.ResolveAsync(external[3], default));
                (await resolver.ResolveAsync(external[2], default)).ShouldBe(owners[2]); // pre-login grant
            }
            for (var i = 0; i < 2; i++)
            {
                var subject = phase == "before" ? owners[i] : await SignIn(external[i]);
                subject.ShouldBe(owners[i]);
                if (phase == "after")
                {
                    (await resolver.ReverseAsync(subject, default)).ShouldBe(external[i]);
                    var local = await db.FrostStreamUsers.SingleAsync(u => u.SubjectId == subject);
                    var sync = await bus.InvokeAsync<UserSessionUpsertRequestMessage, UserSessionUpsertResponseMessage>(
                        UserSessionSubjects.Upsert, new() { Subject = subject, DisplayName = "Same name" });
                    sync!.Success.ShouldBeTrue();
                    sync.UserId.ShouldBe(local.Id);
                }
                var pref = await bus.InvokeAsync<NotificationGetPreferencesRequestMessage, NotificationOperationResponseMessage>(
                    NotificationSubjects.GetPreferences, new() { OwnerSubject = subject });
                pref!.Preferences!.Enabled.ShouldBe(i == 0);
                foreach (var path in new[] { SecretPaths.ForUserCookieProfile(subject, "main"),
                             SecretPaths.ForUserNotificationProvider(subject, "main") })
                {
                    if (phase == "before") await vault.WriteAsync(path, new Dictionary<string, string> { ["marker"] = subject });
                    (await vault.ReadAsync(path))!["marker"].ShouldBe(owners[i]);
                }
                foreach (var target in owners.Take(2))
                {
                    var own = target == owners[i];
                    var id = Guid.Parse(target);
                    var playlist = await new UserPlaylistsRepository(db, clock).GetAsync(subject, id);
                    (playlist is not null).ShouldBe(own);
                    var note = await new UserNotesRepository(db, clock).GetAsync(subject, "video", target);
                    (note is not null).ShouldBe(own);
                    var config = await new DownloadConfigSetsRepository(db, clock).GetAsync(subject, target);
                    (config is not null).ShouldBe(own);
                    var cookie = await bus.InvokeAsync<CookieProfileGetRequestMessage, CookieProfileOperationResponseMessage>(
                        CookieProfileSubjects.Get, new() { OwnerSubject = subject, ProfileKey = target });
                    (cookie!.Entity is not null).ShouldBe(own);
                    var state = await bus.InvokeAsync<WatchStateGetRequest, WatchStateResponse>(
                        WatchStateSubjects.Get, new() { OwnerSubject = subject, MediaGuid = id });
                    state!.Success.ShouldBeTrue();
                    (state.State is not null).ShouldBe(own);
                    var like = await bus.InvokeAsync<MediaLikeStateRequest, MediaLikeStateResponse>(
                        MediaLikeSubjects.Get, new() { OwnerSubject = subject, MediaGuid = id });
                    like!.State!.Liked.ShouldBe(own);
                }
            }
        }
        foreach (var handler in handlers) await handler.StopAsync(default);
    }
}
