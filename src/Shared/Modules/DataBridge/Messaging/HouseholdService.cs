using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataBridge.Data;
using DataBridge.Persistence;
using FrostStream.ApplicationContracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shared.Auth;
using Shared.Messaging;

namespace DataBridge.Messaging;

internal sealed class HouseholdService(IMessageBus bus, IServiceScopeFactory scopes, IClock clock,
    ILogger<HouseholdService> logger) : SubscriptionBackgroundService
{
    protected override async Task RegisterSubscriptionsAsync(CancellationToken ct)
    {
        using (var scope = scopes.CreateScope())
            await HouseholdStore.Initialize(scope.ServiceProvider.GetRequiredService<DataBridgeDbContext>(), ct);

        await SubscribeAsync<SocialCommand>(bus, "household.command", async context =>
        {
            SocialResult result;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DataBridgeDbContext>();
                result = await new HouseholdStore(db, clock).Execute(context.Message, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Household operation failed");
                result = new("Household service unavailable.");
            }
            await context.RespondAsync(result);
        }, "household", ct);
    }
}

internal sealed class HouseholdStore(DataBridgeDbContext db, IClock clock)
{
    private sealed record Settings(bool Sharing = false, string? Pin = null, string? Version = null);
    private sealed record Link(SharedLink Info, string? Password);
    private sealed record Person(string Subject, string Name, long Seen);
    private sealed record Room(string Host, Guid Media, long Changed, bool Playing = false,
        double Position = 0, double Speed = 1, long Revision = 0)
    {
        public Person[] People { get; init; } = [];
        public RoomLine[] Chat { get; init; } = [];
    }

    private sealed record Playback(string Session, Guid Media, long Until);
    private sealed record Profile(string Language = "en", bool Child = false, int Minutes = 0)
    {
        public Playback[] Sessions { get; init; } = [];
        public Guid[] Approved { get; init; } = [];
        public long Day { get; init; }
        public int Used { get; init; }
        public int Extra { get; init; }
        public int Requested { get; init; }
        public long Lease { get; init; }
        public Guid? Media { get; init; }

        public Profile Today(long now) => Day == now / 86400 ? this :
            this with { Day = now / 86400, Used = 0, Extra = 0, Requested = 0, Lease = 0, Media = null };

        public HouseholdMember View(string subject, string name, long now) =>
            new(subject, name, Child, Approved, Minutes,
                Child && Minutes > 0 ? Math.Max(0, Minutes * 60 + Extra - Used) : null,
                Requested, Lease > now ? Media : null, Child
                    ? (Lease > now && Media is Guid id ? [id] : [])
                    : Sessions.Where(x => x.Until > now).Select(x => x.Media).ToArray());
    }

    private DbSet<HouseholdRecord> Rows => db.Set<HouseholdRecord>();
    private static string Token() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    private static string Digest(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    private static string ProfileKey(string subject) => "profile:" + Digest(subject);

    private async Task<T?> Read<T>(string key, CancellationToken ct) where T : class
    {
        var record = await Rows.FindAsync([key], ct);
        return record == null ? null : JsonSerializer.Deserialize<T>(record.Value);
    }

    private async Task Write(string key, object? value, CancellationToken ct)
    {
        var record = await Rows.FindAsync([key], ct);
        if (value == null)
        {
            if (record != null) Rows.Remove(record);
            return;
        }
        var json = JsonSerializer.Serialize(value);
        if (record == null) Rows.Add(new() { Key = key, Value = json });
        else record.Value = json;
    }

    public static async Task Initialize(DataBridgeDbContext db, CancellationToken ct)
    {
        if (db.Database.IsRelational())
            await db.Database.ExecuteSqlRawAsync(db.Sql("Household.Initialize"), ct);
    }

    public async Task<SocialResult> Execute(SocialCommand command, CancellationToken ct)
    {
        // The gate is on the streaming hot path. Avoid writer transactions on each range request.
        if (command.Input.Action == "gate")
        {
            var now = clock.GetCurrentInstant().ToUnixTimeSeconds();
            var profile = (await Read<Profile>(ProfileKey(command.Subject), ct) ?? new()).Today(now);
            return new(Self: profile.View(command.Subject, "", now));
        }
        if (command.Input.Action is "me" or "verify" or "stream" or "redeem" or "inbox" or "panel")
            return await Apply(command, ct);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await db.MutateAsync("Household.Execute", async () =>
                {
                    var result = await Apply(command, ct);
                    if (result.Error == null) await db.SaveChangesAsync(ct);
                    return result;
                }, ct);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3) { db.ChangeTracker.Clear(); }
        }
    }

    private async Task<SocialResult> Apply(SocialCommand command, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant().ToUnixTimeSeconds();
        var subject = command.Subject;
        var input = command.Input;
        var code = input.Code ?? "";
        var text = input.Text?.Trim() ?? "";
        if (code.Length > 128 || text.Length > 500) return new("Input too long.");
        var settings = await Read<Settings>("settings", ct) ?? new();
        if (input.Action is "redeem" or "stream")
        {
            var id = input.Action == "redeem" ? Digest(code) : code;
            var link = await Read<Link>("link:" + id, ct);
            if (!settings.Sharing || link == null || link.Info.Expires <= now) return new("Link unavailable.");
            return new(Links: [link.Info], Verifier: input.Action == "redeem" ? link.Password : null);
        }

        var key = ProfileKey(subject);
        var profile = (await Read<Profile>(key, ct) ?? new()).Today(now);
        var self = profile.View(subject, "", now);
        var locked = settings.Pin != null && settings.Version != command.UnlockVersion;
        if (input.Action == "verify")
            return new(Verifier: settings.Pin, Version: settings.Version);
        if (input.Action == "me")
            return new(Self: self, Language: profile.Language, Locked: locked, PinSet: settings.Pin != null);

        if (command.Manager)
        {
            if (profile.Child) return new("Restricted profile.");
            if (locked) return new(Locked: true, PinSet: true);
            return await Manage(command, settings, now, ct);
        }

        if (input.Action == "language" && text is "en" or "es" or "fr")
        {
            if (profile.Child && locked) return new("Settings locked.");
            await Write(key, profile with { Language = text }, ct);
            return new(Language: text);
        }
        if (input.Action == "request" && profile.Child && profile.Minutes > 0 && input.Minutes is >= 1 and <= 120)
        {
            await Write(key, profile with { Requested = input.Minutes }, ct);
            return new();
        }
        if (input.Action == "pulse")
        {
            if (!profile.Child)
            {
                var sessions = profile.Sessions.Where(x => x.Session != code && x.Until > now).ToList();
                if (input.Playing) sessions.Add(new Playback(code, input.Media, now + 15));
                profile = profile with { Sessions = sessions.TakeLast(20).ToArray() };
                await Write(key, profile, ct);
                return new(Self: profile.View(subject, "", now));
            }
            if (!profile.Approved.Contains(input.Media)) return new("Media not approved.");
            if (!input.Playing)
                profile = profile with { Media = null, Lease = 0,
                    Used = Math.Max(0, profile.Used - (int)Math.Max(0, profile.Lease - now)) };
            else
            {
                // Reserve short, non-overlapping slices, including across simultaneous tabs.
                var seconds = (int)Math.Clamp(now + 12 - profile.Lease, 0, 12);
                seconds = Math.Min(seconds, self.Remaining ?? 12);
                if (profile.Lease <= now && seconds == 0) return new("Daily viewing limit reached.");
                profile = profile with { Used = profile.Used + seconds, Media = input.Media,
                    Lease = Math.Max(now, profile.Lease) + seconds };
            }
            await Write(key, profile, ct);
            return new(Self: profile.View(subject, "", now));
        }
        if (profile.Child) return new("Restricted profile.");
        var inboxKey = "inbox:" + Digest(subject);
        if (input.Action is "inbox" or "dismiss")
        {
            var inbox = await Read<Suggestion[]>(inboxKey, ct) ?? [];
            if (input.Action == "dismiss")
            {
                inbox = inbox.Where(x => x.Id != code).ToArray();
                await Write(inboxKey, inbox, ct);
            }
            return new(Inbox: inbox);
        }
        if (input.Action is "create" or "recommend" && !await db.MediaContentIdVersions.AnyAsync(x => x.MediaGuid == input.Media, ct))
            return new("Archived media not found.");
        var name = await db.FrostStreamUsers.Where(x => x.SubjectId == subject).Select(x => x.DisplayName)
            .FirstOrDefaultAsync(ct) ?? "Viewer";
        if (input.Action == "recommend")
        {
            if (input.Target == null || input.Target == subject ||
                !await db.FrostStreamUsers.AnyAsync(x => x.SubjectId == input.Target, ct) ||
                (await Read<Profile>(ProfileKey(input.Target), ct))?.Child == true)
                return new("Recipient unavailable.");
            var targetKey = "inbox:" + Digest(input.Target);
            var inbox = await Read<Suggestion[]>(targetKey, ct) ?? [];
            await Write(targetKey, inbox.Prepend(new(Token(), input.Media, name, text, now)).Take(100).ToArray(), ct);
            return new();
        }
        if (input.Action is "create" or "sync" or "control" or "chat" or "close")
            return await Together(subject, name, input, ct);
        return new("Unsupported action.");
    }

    private async Task<SocialResult> Together(string subject, string name, SocialInput input, CancellationToken ct)
    {
        var now = clock.GetCurrentInstant().ToUnixTimeMilliseconds();
        var code = input.Action == "create" ? Token() : input.Code;
        var key = "room:" + code;
        var room = input.Action == "create" ? new Room(subject, input.Media, now) : await Read<Room>(key, ct);
        if (room == null || room.Media != input.Media || room.Changed < now - 86400000)
            return new("Room unavailable.");
        var host = room.Host == subject;
        if (input.Action is "control" or "close" && !host) return new("Only the host controls playback.");
        if (input.Action == "close")
        {
            await Write(key, null, ct);
            return new();
        }
        if (input.Action == "control")
        {
            if (input.Position is < 0 or > 604800 || input.Speed is < 0.25 or > 4) return new("Invalid playback state.");
            room = room with { Playing = input.Playing, Speed = input.Speed, Position = input.Position,
                Changed = now, Revision = room.Revision + 1 };
        }
        if (input.Action == "chat" && !string.IsNullOrWhiteSpace(input.Text))
            room = room with { Chat = room.Chat.Append(new RoomLine(name, input.Text.Trim(), now)).TakeLast(75).ToArray() };
        var people = room.People.Where(x => x.Seen > now - 15000 && x.Subject != subject)
            .Append(new Person(subject, name, now)).ToArray();
        if (people.Length > 30) return new("Room full.");
        if (input.Action != "sync" || !room.People.Any(x => x.Subject == subject && x.Seen > now - 5000))
            await Write(key, room with { People = people }, ct);
        var position = room.Position + (room.Playing ? (now - room.Changed) * room.Speed / 1000 : 0);
        return new(Room: new(code!, room.Media, host, room.Playing, position, room.Speed,
            people.OrderBy(x => x.Subject).Select(x => x.Name).ToArray(), room.Chat, room.Revision));
    }

    private async Task<SocialResult> Manage(SocialCommand command, Settings settings, long now, CancellationToken ct)
    {
        var input = command.Input;
        var target = input.Target ?? "";
        switch (input.Action)
        {
            case "settings":
                await Write("settings", settings with { Sharing = input.Enabled }, ct);
                return new();
            case "pin":
                await Write("settings", settings with { Pin = command.Verifier, Version = Token() }, ct);
                return new();
            case "panel":
                var people = await db.FrostStreamUsers.AsNoTracking().OrderBy(x => x.DisplayName).ToListAsync(ct);
                var rows = await Rows.AsNoTracking().Where(x => x.Key.StartsWith("profile:") ||
                    x.Key.StartsWith("link:")).ToDictionaryAsync(x => x.Key, x => x.Value, ct);
                var members = people.Select(user =>
                {
                    var person = JsonSerializer.Deserialize<Profile>(rows.GetValueOrDefault(ProfileKey(user.SubjectId), "{}"))!;
                    return person.Today(now).View(user.SubjectId, user.DisplayName, now);
                }).ToArray();
                var links = rows.Where(x => x.Key.StartsWith("link:")).Select(x => JsonSerializer.Deserialize<Link>(x.Value)!.Info)
                    .Where(x => x.Expires > now).OrderBy(x => x.Expires).ToArray();
                return new(Members: members, Links: links, Sharing: settings.Sharing, PinSet: settings.Pin != null);
            case "profile":
            case "approve":
            case "decline":
                if (target == command.Subject || target == AuthConstants.SingleUserSubject ||
                    !await db.FrostStreamUsers.AnyAsync(x => x.SubjectId == target, ct)) return new("Invalid account.");
                var key = ProfileKey(target);
                var profile = (await Read<Profile>(key, ct) ?? new()).Today(now);
                if (input.Action == "profile")
                {
                    if (input.Minutes is < 0 or > 1440 || input.Approved?.Length > 500) return new("Invalid limits.");
                    profile = profile with { Child = input.Enabled, Minutes = input.Minutes,
                        Used = profile.Child ? profile.Used : 0, Extra = 0, Sessions = [],
                        Approved = input.Approved?.Distinct().ToArray() ?? [], Lease = 0, Media = null, Requested = 0 };
                }
                else profile = profile with { Extra = profile.Extra + (input.Action == "approve" ? profile.Requested * 60 : 0), Requested = 0 };
                await Write(key, profile, ct);
                return new();
            case "revoke":
                await Write("link:" + input.Code, null, ct);
                return new();
            case "share":
                if (!settings.Sharing || input.Minutes is < 1 or > 525600 || !(input.Play || input.Download))
                    return new("Enable sharing, choose permissions and set expiry within one year.");
                Guid[] items = [input.Media];
                if (input.Playlist != Guid.Empty)
                {
                    if (!await db.UserPlaylists.AnyAsync(p => p.OwnerSubject == command.Subject && p.PlaylistId == input.Playlist, ct))
                        return new("Playlist unavailable.");
                    items = await db.UserPlaylistItems.Where(x => x.PlaylistId == input.Playlist).OrderBy(x => x.Position)
                        .Select(x => x.MediaGuid).Take(101).ToArrayAsync(ct);
                }
                if (items.Length is 0 or > 100 || items.Contains(Guid.Empty)) return new("Choose 1–100 videos.");
                if (input.Approved == null) return new(Items: items);
                if (!items.SequenceEqual(input.Approved)) return new("Playlist changed. Try again.");
                var secret = Token();
                var link = new SharedLink(Digest(secret), command.Subject, input.Text?.Trim() ?? "", items,
                    now + input.Minutes * 60, input.Play, input.Download, command.Verifier != null);
                await Write("link:" + link.Id, new Link(link, command.Verifier), ct);
                return new(Secret: secret);
            default: return new("Unsupported management action.");
        }
    }
}
