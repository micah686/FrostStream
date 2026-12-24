using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using System.Data.Common;
using DataBridge.Persistence;
using Shared.Database;
using Shared.Messaging;

namespace DataBridge.Data;

public sealed class UserNotesRepository(DataBridgeDbContext db, IClock clock) : IUserNotesRepository
{
    private const int MaxNoteLength = 8192;

    public async Task<UserNoteMutationResult> UpsertAsync(
        string ownerSubject,
        string targetType,
        string targetId,
        string note,
        CancellationToken ct = default)
    {
        var normalized = await NormalizeAndValidateAsync(ownerSubject, targetType, targetId, ct);
        if (!normalized.Success)
            return UserNoteMutationResult.Fail(normalized.ErrorCode!, normalized.ErrorMessage!);

        if (normalized.TargetType!.StartsWith("library-", StringComparison.Ordinal) && note is { Length: > MaxNoteLength })
            return UserNoteMutationResult.Fail("validation", "Library preferences exceed the storage limit.");

        var normalizedNote = NormalizeNote(note);
        if (normalizedNote is null)
            return UserNoteMutationResult.Fail("validation", "note is required.");

        var owner = ownerSubject.Trim();
        var existing = await FindTrackedNoteAsync(owner, normalized.TargetType!, normalized.TargetId!, ct);
        if (existing is null)
        {
            var added = new UserNoteEntity
            {
                OwnerSubject = owner,
                TargetType = normalized.TargetType!,
                TargetId = normalized.TargetId!,
                Note = normalizedNote
            };
            db.UserNotes.Add(added);
            try
            {
                await db.SaveChangesAsync(ct);
                return UserNoteMutationResult.Ok(added);
            }
            catch (DbUpdateException ex) when (ApplicationDatabaseErrors.IsUniqueViolation(ex))
            {
                // Another request may have saved this Watch Later entry or note first.
                db.Entry(added).State = EntityState.Detached;
                existing = await FindTrackedNoteAsync(owner, added.TargetType, added.TargetId, ct);
                if (existing is null)
                    throw;
            }
        }

        if (existing.TargetType == UserNoteTargetTypes.WatchLater)
            return UserNoteMutationResult.Ok(existing);

        existing.Note = normalizedNote;
        existing.UpdatedAt = clock.GetCurrentInstant();
        await db.SaveChangesAsync(ct);
        return UserNoteMutationResult.Ok(existing);
    }

    private Task<UserNoteEntity?> FindTrackedNoteAsync(
        string ownerSubject, string targetType, string targetId, CancellationToken ct)
        => db.UserNotes.FirstOrDefaultAsync(x =>
            x.OwnerSubject == ownerSubject && x.TargetType == targetType && x.TargetId == targetId, ct);

    public async Task<UserNoteEntity?> GetAsync(
        string ownerSubject,
        string targetType,
        string targetId,
        CancellationToken ct = default)
    {
        var normalized = NormalizeTarget(targetType, targetId);
        if (string.IsNullOrWhiteSpace(ownerSubject) || normalized is null)
            return null;

        return await db.UserNotes
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.OwnerSubject == ownerSubject &&
                x.TargetType == normalized.Value.TargetType &&
                x.TargetId == normalized.Value.TargetId, ct);
    }

    public async Task<bool> DeleteAsync(
        string ownerSubject,
        string targetType,
        string targetId,
        CancellationToken ct = default)
    {
        var normalized = NormalizeTarget(targetType, targetId);
        if (string.IsNullOrWhiteSpace(ownerSubject) || normalized is null)
            return false;

        if (normalized.Value.TargetType.StartsWith("library-", StringComparison.Ordinal) && !IsInMemory())
        {
            var count = await db.UserNotes.Where(x => x.OwnerSubject == ownerSubject
                && x.TargetType == normalized.Value.TargetType && x.TargetId == normalized.Value.TargetId).ExecuteDeleteAsync(ct);
            return count > 0;
        }

        var existing = await FindTrackedNoteAsync(ownerSubject, normalized.Value.TargetType, normalized.Value.TargetId, ct);
        if (existing is null)
            return false;

        db.UserNotes.Remove(existing);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<UserNoteSearchResult> SearchAsync(
        string ownerSubject,
        string query,
        string? targetType,
        int pageSize,
        int pageOffset,
        CancellationToken ct = default,
        Guid? bookmarkMediaGuid = null)
    {
        var normalizedType = string.IsNullOrWhiteSpace(targetType)
            ? null
            : UserNoteTargetTypes.Normalize(targetType);
        if (!string.IsNullOrWhiteSpace(targetType) && normalizedType is null)
            return new UserNoteSearchResult([], 0, false);

        var size = Math.Clamp(pageSize, 1, 200);
        var offset = Math.Max(0, pageOffset);
        var normalizedQuery = query.Trim();

        IQueryable<UserNoteEntity> notes = db.UserNotes
            .AsNoTracking()
            .Where(x => x.OwnerSubject == ownerSubject);

        if (normalizedType is not null)
            notes = notes.Where(x => x.TargetType == normalizedType);
        else
            notes = notes.Where(x => x.TargetType == UserNoteTargetTypes.Video
                || x.TargetType == UserNoteTargetTypes.Channel
                || x.TargetType == UserNoteTargetTypes.Playlist);

        if (bookmarkMediaGuid is { } mediaGuid && normalizedType == UserNoteTargetTypes.Bookmark)
        {
            var prefix = mediaGuid.ToString("N");
            notes = notes.Where(x => x.TargetId.StartsWith(prefix));
        }

        if (!string.IsNullOrWhiteSpace(normalizedQuery))
            notes = ApplyNoteSearch(notes, normalizedQuery);

        var total = await notes.CountAsync(ct);
        var items = await notes
            .OrderByDescending(x => x.UpdatedAt)
            .ThenBy(x => x.Id)
            .Skip(offset)
            .Take(size)
            .ToListAsync(ct);

        return new UserNoteSearchResult(items, total, offset + items.Count < total);
    }

    public Task<IReadOnlyDictionary<Guid, string>> GetVideoNotesAsync(
        string ownerSubject,
        IReadOnlyCollection<Guid> mediaGuids,
        CancellationToken ct = default)
        => GetGuidTargetNotesAsync(ownerSubject, UserNoteTargetTypes.Video, mediaGuids, ct);

    public async Task<IReadOnlyDictionary<long, string>> GetChannelNotesAsync(
        string ownerSubject,
        IReadOnlyCollection<long> accountIds,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ownerSubject) || accountIds.Count == 0)
            return new Dictionary<long, string>();

        var ids = accountIds
            .Distinct()
            .Select(x => x.ToString(CultureInfo.InvariantCulture))
            .ToArray();

        var rows = await db.UserNotes
            .AsNoTracking()
            .Where(x => x.OwnerSubject == ownerSubject
                && x.TargetType == UserNoteTargetTypes.Channel
                && ids.Contains(x.TargetId))
            .ToListAsync(ct);

        return rows.ToDictionary(
            x => long.Parse(x.TargetId, CultureInfo.InvariantCulture),
            x => x.Note);
    }

    public Task<IReadOnlyDictionary<Guid, string>> GetPlaylistNotesAsync(
        string ownerSubject,
        IReadOnlyCollection<Guid> playlistIds,
        CancellationToken ct = default)
        => GetGuidTargetNotesAsync(ownerSubject, UserNoteTargetTypes.Playlist, playlistIds, ct);

    public async Task<IReadOnlyList<Guid>> SearchVideoNoteTargetsAsync(
        string ownerSubject,
        string query,
        int limit,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ownerSubject) || string.IsNullOrWhiteSpace(query))
            return [];

        var boundedLimit = Math.Clamp(limit, 1, 200);
        var rows = await ApplyNoteSearch(db.UserNotes.AsNoTracking().Where(x =>
                x.OwnerSubject == ownerSubject &&
                x.TargetType == UserNoteTargetTypes.Video), query.Trim())
            .OrderByDescending(x => x.UpdatedAt)
            .Take(boundedLimit)
            .Select(x => x.TargetId)
            .ToListAsync(ct);

        return rows
            .Select(x => Guid.TryParseExact(x, "N", out var guid) ? guid : (Guid?)null)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .ToArray();
    }

    private async Task<IReadOnlyDictionary<Guid, string>> GetGuidTargetNotesAsync(
        string ownerSubject,
        string targetType,
        IReadOnlyCollection<Guid> targetIds,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ownerSubject) || targetIds.Count == 0)
            return new Dictionary<Guid, string>();

        var ids = targetIds.Distinct().Select(x => x.ToString("N")).ToArray();
        var rows = await db.UserNotes
            .AsNoTracking()
            .Where(x => x.OwnerSubject == ownerSubject
                && x.TargetType == targetType
                && ids.Contains(x.TargetId))
            .ToListAsync(ct);

        return rows.ToDictionary(
            x => Guid.ParseExact(x.TargetId, "N"),
            x => x.Note);
    }

    private IQueryable<UserNoteEntity> ApplyNoteSearch(IQueryable<UserNoteEntity> query, string value)
    {
        if (IsInMemory())
        {
            var lower = value.ToLowerInvariant();
            return query.Where(x => x.Note.ToLower().Contains(lower));
        }

        return query.Where(x => PersistenceFunctions.ILike(x.Note, "%" + EscapeLike(value) + "%", "\\"));
    }

    private async Task<TargetValidationResult> NormalizeAndValidateAsync(
        string ownerSubject,
        string targetType,
        string targetId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ownerSubject))
            return TargetValidationResult.Fail("validation", "owner is required.");

        var normalized = NormalizeTarget(targetType, targetId);
        if (normalized is null)
            return TargetValidationResult.Fail("validation", "target type or target id is invalid.");

        var exists = await TargetExistsAsync(ownerSubject, normalized.Value.TargetType, normalized.Value.TargetId, ct);
        if (!exists)
            return TargetValidationResult.Fail("target_not_found", $"Target '{normalized.Value.TargetType}/{normalized.Value.TargetId}' was not found.");

        return TargetValidationResult.Ok(normalized.Value.TargetType, normalized.Value.TargetId);
    }

    private async Task<bool> TargetExistsAsync(string ownerSubject, string targetType, string targetId, CancellationToken ct)
    {
        return targetType switch
        {
            UserNoteTargetTypes.Video or UserNoteTargetTypes.WatchLater or UserNoteTargetTypes.LibraryVideo
                => await db.Media.AnyAsync(x => x.MediaGuid == Guid.ParseExact(targetId, "N"), ct),
            UserNoteTargetTypes.Bookmark => await BookmarkMediaExistsAsync(targetId, ct),
            UserNoteTargetTypes.Playlist => await PlaylistExistsAsync(ownerSubject, Guid.ParseExact(targetId, "N"), ct),
            UserNoteTargetTypes.LibraryPlaylist => await db.UserPlaylists.AnyAsync(
                x => x.OwnerSubject == ownerSubject && x.PlaylistId == Guid.ParseExact(targetId, "N"), ct),
            UserNoteTargetTypes.LibraryRule => true,
            UserNoteTargetTypes.Channel or UserNoteTargetTypes.LibraryChannel => await ChannelExistsAsync(long.Parse(targetId, CultureInfo.InvariantCulture), ct),
            _ => false
        };
    }

    private Task<bool> BookmarkMediaExistsAsync(string targetId, CancellationToken ct)
    {
        var mediaGuid = Guid.ParseExact(targetId[..32], "N");
        return db.Media.AnyAsync(x => x.MediaGuid == mediaGuid, ct);
    }

    private async Task<bool> PlaylistExistsAsync(string ownerSubject, Guid playlistId, CancellationToken ct)
        => await db.Playlists.AnyAsync(x => x.PlaylistId == playlistId, ct)
            || await db.UserPlaylists.AnyAsync(x => x.OwnerSubject == ownerSubject && x.PlaylistId == playlistId, ct);

    private async Task<bool> ChannelExistsAsync(long accountId, CancellationToken ct)
    {
        if (IsInMemory())
            return true;

        var conn = db.Database.GetDbConnection();
        var opened = conn.State != ConnectionState.Open;
        if (opened)
            await db.Database.OpenConnectionAsync(ct);

        try
        {
            await using var cmd = ApplicationDbCommands.Create(
                conn.Sql("UserNotesRepository.ChannelExistsAsync.1"),
                conn);
            cmd.Parameters.AddWithValue("@account_id", accountId);
            return Convert.ToBoolean(await cmd.ExecuteScalarAsync(ct) ?? false);
        }
        finally
        {
            if (opened)
                await db.Database.CloseConnectionAsync();
        }
    }

    private static (string TargetType, string TargetId)? NormalizeTarget(string targetType, string targetId)
    {
        var type = UserNoteTargetTypes.Normalize(targetType);
        if (type is null || string.IsNullOrWhiteSpace(targetId))
            return null;

        var trimmedId = targetId.Trim();
        return type switch
        {
            UserNoteTargetTypes.Video or UserNoteTargetTypes.WatchLater or UserNoteTargetTypes.LibraryVideo when Guid.TryParse(trimmedId, out var id)
                => (type, id.ToString("N")),
            UserNoteTargetTypes.Bookmark when trimmedId.Length == 64
                && Guid.TryParseExact(trimmedId[..32], "N", out var mediaGuid)
                && Guid.TryParseExact(trimmedId[32..], "N", out var bookmarkId)
                => (type, mediaGuid.ToString("N") + bookmarkId.ToString("N")),
            UserNoteTargetTypes.Playlist or UserNoteTargetTypes.LibraryPlaylist or UserNoteTargetTypes.LibraryRule when Guid.TryParse(trimmedId, out var id) => (type, id.ToString("N")),
            UserNoteTargetTypes.Channel or UserNoteTargetTypes.LibraryChannel when long.TryParse(trimmedId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
                => (type, id.ToString(CultureInfo.InvariantCulture)),
            _ => null
        };
    }

    private static string? NormalizeNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return null;

        var trimmed = note.Trim();
        return trimmed.Length > MaxNoteLength ? trimmed[..MaxNoteLength] : trimmed;
    }

    private static string EscapeLike(string value)
        => value
            .Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

    private bool IsInMemory()
        => string.Equals(db.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal);

    private sealed record TargetValidationResult(
        bool Success,
        string? TargetType = null,
        string? TargetId = null,
        string? ErrorCode = null,
        string? ErrorMessage = null)
    {
        public static TargetValidationResult Ok(string targetType, string targetId) => new(true, targetType, targetId);

        public static TargetValidationResult Fail(string code, string message) => new(false, ErrorCode: code, ErrorMessage: message);
    }
}
