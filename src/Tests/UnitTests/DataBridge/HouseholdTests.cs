using DataBridge.Messaging;
using NodaTime;
using Shared.Messaging;
using Shouldly;
using TUnit.Core;

namespace UnitTests.DataBridge;

public sealed class HouseholdTests
{
    private sealed class Clock : IClock
    {
        public Instant Now = Instant.FromUtc(2026, 12, 1, 10, 0);
        public Instant GetCurrentInstant() => Now;
        public void Advance(int seconds) => Now += Duration.FromSeconds(seconds);
    }

    [Test]
    public Task Panel_Tracks_Separate_Active_Sessions_And_Drops_Stale_Ones() => CoreRepositoryPersistenceTests.Both(async f =>
    {
        var clock = new Clock();
        await HouseholdStore.Initialize(f.Db, default);
        var store = new HouseholdStore(f.Db,clock);
        f.Db.FrostStreamUsers.Add(new() { SubjectId="viewer",DisplayName="Viewer",Id=Guid.NewGuid() });
        await f.Db.SaveChangesAsync();
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        await store.Execute(new("viewer",new("pulse",id,Code:"tab1",Playing:true)),default);
        await store.Execute(new("viewer",new("pulse",other,Code:"tab2",Playing:true)),default);
        var panel = new SocialCommand("parent",new("panel"),true);
        (await store.Execute(panel,default)).Members!.Single().Sessions.ShouldBe([id,other]);
        clock.Advance(16);
        (await store.Execute(panel,default)).Members!.Single().Sessions.ShouldBeEmpty();
    });

    [Test]
    public Task Links_Are_Opt_In_Scoped_Expiring_And_Revocable() => CoreRepositoryPersistenceTests.Both(async f =>
    {
        var clock = new Clock();
        await HouseholdStore.Initialize(f.Db, default);
        var store = new HouseholdStore(f.Db, clock);
        var id = await f.SeedMetadata();
        var cmd = new SocialCommand("owner", new("share", Media:id, Minutes:30, Approved:[id]), true);
        Task<SocialResult> Send(SocialCommand command) => store.Execute(command, default);
        (await Send(cmd)).Error.ShouldNotBeNull();
        (await Send(new("owner", new("settings", Enabled:true), true))).Error.ShouldBeNull();
        var link = await Send(cmd with { Verifier = "hash" });
        var redeem = new SocialCommand("", new("redeem", Code:link.Secret));
        var opened = await Send(redeem);
        opened.Verifier.ShouldBe("hash");
        var item = opened.Links!.Single();
        item.Media.ShouldBe([id]);
        item.Download.ShouldBeFalse();
        item.Id.ShouldNotBe(link.Secret);
        var stream = new SocialCommand("", new("stream", Code:item.Id));
        (await Send(stream)).Error.ShouldBeNull();
        (await Send(new("owner", new("revoke", Code:item.Id), true))).Error.ShouldBeNull();
        (await Send(stream)).Error.ShouldNotBeNull();
        var another = await Send(cmd);
        clock.Advance(1800);
        (await Send(new("", new("redeem", Code:another.Secret)))).Error.ShouldNotBeNull();
        var playlist = Guid.NewGuid();
        f.Db.UserPlaylists.Add(new() { OwnerSubject="owner", Name="Mix", PlaylistId=playlist });
        f.Db.UserPlaylistItems.Add(new() { PlaylistId=playlist, MediaGuid=id, Position=1 });
        await f.Db.SaveChangesAsync();
        var share = cmd with { Input = new("share", Playlist:playlist, Minutes:60) };
        (await Send(share with { Subject = "another" })).Error.ShouldNotBeNull();
        (await Send(share)).Items.ShouldBe([id]);
        (await Send(share with { Input=share.Input with { Approved=[Guid.NewGuid()] } })).Error.ShouldNotBeNull();
    });

    [Test]
    public Task Rooms_Enforce_Host_Media_Drift_And_Chat_Isolation() => CoreRepositoryPersistenceTests.Both(async f =>
    {
        var clock = new Clock();
        await HouseholdStore.Initialize(f.Db, default);
        var store = new HouseholdStore(f.Db, clock);
        var id = await f.SeedMetadata();
        f.Db.MediaContentIdVersions.Add(new() { MediaGuid=id, StoragePath="movie.mp4", StorageKey="default",
            VersionNum=1, ContentHashXxh128=new string('a',32) });
        await f.Db.SaveChangesAsync();
        Task<SocialResult> Send(string subject, SocialInput input) => store.Execute(new(subject,input),default);
        var code = (await Send("host",new("create",id))).Room!.Code;
        var command = new SocialInput("control",id,Code:code,Position:20,Playing:true,Speed:2);
        (await Send("guest",command)).Error.ShouldNotBeNull();
        (await Send("host",command)).Error.ShouldBeNull();
        clock.Advance(5);
        var sync = new SocialInput("sync",id,Code:code);
        (await Send("guest",sync with { Media = Guid.NewGuid() })).Error.ShouldNotBeNull();
        var guest = (await Send("guest",sync)).Room!;
        guest.Position.ShouldBe(30);
        guest.People.Length.ShouldBe(2);
        (await Send("guest",new("chat",id,Code:code,Text:"hello"))).Error.ShouldBeNull();
        (await Send("host",sync)).Room!.Chat.Single().Text.ShouldBe("hello");
        (await Send("host",new("create",id))).Room!.Chat.ShouldBeEmpty();
        (await Send("host",new("close",id,Code:code))).Error.ShouldBeNull();
        (await Send("guest",sync)).Error.ShouldNotBeNull();
    });

    [Test]
    public Task Child_Approval_Allowance_Extension_Reset_And_Setting_Locks() => CoreRepositoryPersistenceTests.Both(async f =>
    {
        var clock = new Clock();
        await HouseholdStore.Initialize(f.Db, default);
        var store = new HouseholdStore(f.Db, clock);
        f.Db.FrostStreamUsers.Add(new() { SubjectId="child",DisplayName="Child",Id=Guid.NewGuid() });
        await f.Db.SaveChangesAsync();
        var id = await f.SeedMetadata();
        f.Db.MediaContentIdVersions.Add(new() { MediaGuid=id, StoragePath="movie.mp4", StorageKey="default",
            VersionNum=1, ContentHashXxh128=new string('a',32) });
        await f.Db.SaveChangesAsync();
        Task<SocialResult> Child(SocialInput input) => store.Execute(new("child",input),default);
        Task<SocialResult> Manage(SocialInput input) => store.Execute(new("parent",input,true),default);
        (await Manage(new("profile",Target:"child",Minutes:1,Approved:[id],Enabled:true))).Error.ShouldBeNull();
        var pulse = new SocialInput("pulse",id,Playing:true);
        (await Child(pulse with { Media = Guid.NewGuid() })).Error.ShouldNotBeNull();
        (await Child(new("create",id))).Error.ShouldNotBeNull();
        for (var i=0;i<5;i++)
        {
            var first = await Child(pulse);
            first.Error.ShouldBeNull();
            (await Child(pulse)).Self!.Remaining.ShouldBe(first.Self!.Remaining);
            clock.Advance(12);
        }
        (await Child(pulse)).Error.ShouldNotBeNull();
        (await Child(new("request",Minutes:10))).Error.ShouldBeNull();
        (await Child(new("approve",Target:"child"))).Error.ShouldNotBeNull();
        (await Manage(new("approve",Target:"child"))).Error.ShouldBeNull();
        (await Child(new("me"))).Self!.Remaining.ShouldBe(600);
        clock.Advance(86400);
        (await Child(new("me"))).Self!.Remaining.ShouldBe(60);
        await store.Execute(new("parent",new("pin"),true,Verifier:"hash"),default);
        (await Manage(new("panel"))).Locked.ShouldBeTrue();
        (await Child(new("language",Text:"es"))).Error.ShouldNotBeNull();
        var version = (await Child(new("verify"))).Version;
        await store.Execute(new("child",new("language",Text:"fr"),UnlockVersion:version),default);
        (await Child(new("me"))).Language.ShouldBe("fr");
    });

    [Test]
    public Task Suggestions_Stay_In_Recipient_Inbox() => CoreRepositoryPersistenceTests.Both(async f =>
    {
        await HouseholdStore.Initialize(f.Db, default);
        var store = new HouseholdStore(f.Db,new Clock());
        f.Db.FrostStreamUsers.Add(new() { SubjectId="user",DisplayName="Viewer",Id=Guid.NewGuid() });
        await f.Db.SaveChangesAsync();
        var id = await f.SeedMetadata();
        f.Db.MediaContentIdVersions.Add(new() { MediaGuid=id, StoragePath="movie.mp4", StorageKey="default",
            VersionNum=1, ContentHashXxh128=new string('a',32) });
        await f.Db.SaveChangesAsync();
        await store.Execute(new("sender",new("recommend",id,Target:"user")),default);
        var inbox = new SocialCommand("user",new("inbox"));
        (await store.Execute(inbox with { Subject="sender" },default)).Inbox.ShouldBeEmpty();
        var item = (await store.Execute(inbox,default)).Inbox!.Single();
        item.Media.ShouldBe(id);
        await store.Execute(new("user",new("dismiss",Code:item.Id)),default);
        (await store.Execute(inbox,default)).Inbox.ShouldBeEmpty();
    });
}
