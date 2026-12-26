using System.Text.Json;
using System.Text.Json.Nodes;
using DataBridge.Data;
using Microsoft.EntityFrameworkCore;
using Shared.Messaging;

namespace DataBridge.Messaging;

internal static class NotificationInbox
{
    // Keep provider settings and history in the same portable user document.
    public static async Task<InboxResponse> AccessAsync(DataBridgeDbContext db, InboxRequest request,
        InboxItem? append = null, CancellationToken ct = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            var user = await db.FrostStreamUsers.SingleOrDefaultAsync(x => x.SubjectId == request.OwnerSubject, ct);
            if (user is null) return new([]);
            var root = JsonNode.Parse(user.Preferences ?? "{}")!.AsObject();
            var items = root["inbox"]?.Deserialize<List<InboxItem>>() ?? [];
            if (append is null && request.ReadIds.Length == 0) return new(items);
            if (append is not null)
            {
                items.Insert(0, append);
                if (items.Count > 100) items.RemoveRange(100, items.Count - 100);
            }
            for (var i = 0; i < items.Count; i++)
                if (request.ReadIds.Contains(items[i].Id)) items[i] = items[i] with { Read = true };

            root["inbox"] = JsonSerializer.SerializeToNode(items);
            user.Preferences = root.ToJsonString();
            try
            {
                await db.SaveChangesAsync(ct);
                return new(items);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 4)
            {
                db.Entry(user).State = EntityState.Detached;
            }
        }
    }
}
