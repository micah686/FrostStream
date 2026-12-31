using System.Data.Common;
using System.Text.RegularExpressions;
using DataBridge.Persistence;
using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Logging;
using Shared.Messaging;

namespace DataBridge.Messaging;

public sealed class PersonalTagConsumerService(
    IMessageBus bus, ApplicationDatabase database, ILogger<PersonalTagConsumerService> logger) : SubscriptionBackgroundService
{
    private static readonly string[] RuleFields = ["title", "description", "creator", "handle", "platform"];
    private string Prefix => database.Provider == PersistenceProvider.Sqlite ? "metadata_" : "metadata.";

    protected override Task RegisterSubscriptionsAsync(CancellationToken stoppingToken) =>
        SubscribeAsync<PersonalTagRequest>(bus, PersonalTagRequest.Subject, HandleAsync, "databridge-personal-tags", stoppingToken);

    private async Task HandleAsync(IMessageContext<PersonalTagRequest> context)
    {
        PersonalTagResponse response;
        try
        {
            response = await ExecuteAsync(context.Message);
        }
        catch (Exception ex) when (ApplicationDatabaseErrors.IsUniqueViolation(ex))
        {
            response = new("A tag with that name already exists.", 409);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Personal tag operation {Operation} failed.", context.Message.Operation);
            response = new("The personal tag operation failed.", 500);
        }

        await context.RespondAsync(response);
    }

    private async Task<PersonalTagResponse> ExecuteAsync(PersonalTagRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Owner))
            return new("A profile is required.", 401);

        await using var connection = await database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        PersonalTagResponse response = request.Operation switch
        {
            PersonalTagOperation.List => new(Tags: await ReadTags(), Rules: await ReadRules()),
            PersonalTagOperation.ReadTarget => await ReadTarget(),
            PersonalTagOperation.SaveTag => await SaveTag(),
            PersonalTagOperation.SaveRule => await SaveRule(),
            PersonalTagOperation.DeleteTag => await Delete("personal_tags", "tag_id"),
            PersonalTagOperation.DeleteRule => await Delete("personal_tag_rules", "rule_id"),
            PersonalTagOperation.Assign => await Assign(request.TagId ?? "", request.Add),
            _ => new("Unknown personal tag operation.", 400)
        };

        if (response.Error is null)
            await transaction.CommitAsync();
        return response;

        DbCommand Command(string sql, params (string Name, object? Value)[] parameters)
        {
            var command = ApplicationDbCommands.Create(connection, sql, transaction);
            command.Parameters.AddWithValue("owner", request.Owner);
            foreach (var (name, value) in parameters)
                command.Parameters.AddWithValue(name, value);
            return command;
        }

        async Task<List<PersonalTag>> ReadTags()
        {
            await using var command = Command($"SELECT tag_id, name, color FROM {Prefix}personal_tags WHERE owner_subject = @owner ORDER BY name_key");
            await using var reader = await command.ExecuteReaderAsync();
            var tags = new List<PersonalTag>();
            while (await reader.ReadAsync())
                tags.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            return tags;
        }

        async Task<List<PersonalTagRule>> ReadRules()
        {
            await using var command = Command($"SELECT rule_id, tag_id, field, pattern FROM {Prefix}personal_tag_rules WHERE owner_subject = @owner ORDER BY rule_id");
            await using var reader = await command.ExecuteReaderAsync();
            var rules = new List<PersonalTagRule>();
            while (await reader.ReadAsync())
                rules.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            return rules;
        }

        async Task<PersonalTagResponse> SaveTag()
        {
            var name = request.Name?.Trim();
            var color = request.Color;
            if (name is not { Length: > 0 and <= 80 } || name.Any(char.IsControl) ||
                color is null || !Regex.IsMatch(color, @"\A#[0-9a-fA-F]{6}\z"))
                return new("Enter a tag name of 1–80 characters and a valid color.", 400);

            var hasTargets = request.Videos is { Length: > 0 } || request.Channels is { Length: > 0 };
            if (hasTargets && request.Id is not null)
                return new("Only new tags can be created with assignments.", 400);

            var id = request.Id ?? Guid.NewGuid().ToString("N");
            var sql = request.Id is null
                ? $"INSERT INTO {Prefix}personal_tags (owner_subject, tag_id, name, name_key, color) VALUES (@owner, @id, @name, @key, @color)"
                : $"UPDATE {Prefix}personal_tags SET name = @name, name_key = @key, color = @color WHERE owner_subject = @owner AND tag_id = @id";
            await using var command = Command(sql, ("id", id), ("name", name), ("key", name.ToUpperInvariant()), ("color", color));
            if (await command.ExecuteNonQueryAsync() == 0)
                return new("Tag not found.", 404);
            if (hasTargets && (await Assign(id, add: true)) is { Error: not null } failure)
                return failure;
            return new(Tag: new(id, name, color));
        }

        async Task<PersonalTagResponse> SaveRule()
        {
            var pattern = request.Pattern?.Trim();
            if (!RuleFields.Contains(request.Field) || pattern is not { Length: > 0 and <= 300 } || pattern.Contains('\0'))
                return new("Choose a metadata field and enter 1–300 characters to match.", 400);

            var id = request.Id ?? Guid.NewGuid().ToString("N");
            var sql = request.Id is null
                ? $"""
                   INSERT INTO {Prefix}personal_tag_rules (owner_subject, rule_id, tag_id, field, pattern)
                   SELECT owner_subject, @id, tag_id, @field, @pattern FROM {Prefix}personal_tags
                   WHERE owner_subject = @owner AND tag_id = @tag
                   """
                : $"""
                   UPDATE {Prefix}personal_tag_rules SET tag_id = @tag, field = @field, pattern = @pattern
                   WHERE owner_subject = @owner AND rule_id = @id
                     AND EXISTS (SELECT 1 FROM {Prefix}personal_tags WHERE owner_subject = @owner AND tag_id = @tag)
                   """;
            await using var command = Command(sql, ("id", id), ("tag", request.TagId ?? ""), ("field", request.Field), ("pattern", pattern));
            return await command.ExecuteNonQueryAsync() == 0 ? new("Tag or rule not found.", 404) : new();
        }

        async Task<PersonalTagResponse> Delete(string table, string column)
        {
            await using var command = Command($"DELETE FROM {Prefix}{table} WHERE owner_subject = @owner AND {column} = @id", ("id", request.Id ?? ""));
            return await command.ExecuteNonQueryAsync() == 0 ? new("Item not found.", 404) : new();
        }

        async Task<PersonalTagResponse> Assign(string tagId, bool add)
        {
            var videos = request.Videos ?? [];
            var channels = request.Channels ?? [];
            if (videos.Length + channels.Length is < 1 or > 100 || videos.Any(id => id == Guid.Empty) || channels.Any(id => id <= 0))
                return new("Select 1–100 videos or channels.", 400);

            // Hold a write lock on the tag until the batch commits so it cannot be deleted mid-update.
            await using var tag = Command($"UPDATE {Prefix}personal_tags SET color = color WHERE owner_subject = @owner AND tag_id = @tag", ("tag", tagId));
            if (await tag.ExecuteNonQueryAsync() == 0)
                return new("Tag not found.", 404);

            foreach (var video in videos.Distinct().Order())
                if (!await ChangeTarget("personal_tag_videos", "media_guid", database.Table("media.media"), "media_guid", video))
                    return new("A selected video no longer exists.", 404);
            foreach (var channel in channels.Distinct().Order())
                if (!await ChangeTarget("personal_tag_channels", "account_id", database.Table("metadata.accounts"), "id", channel))
                    return new("A selected channel no longer exists.", 404);
            return new();

            async Task<bool> ChangeTarget(string table, string column, string source, string sourceColumn, object id)
            {
                var sql = add
                    ? $"""
                       INSERT INTO {Prefix}{table} (owner_subject, tag_id, {column})
                       SELECT @owner, @tag, {sourceColumn} FROM {source} WHERE {sourceColumn} = @target
                       ON CONFLICT (owner_subject, {column}, tag_id) DO NOTHING
                       """
                    : $"DELETE FROM {Prefix}{table} WHERE owner_subject = @owner AND tag_id = @tag AND {column} = @target";
                await using var command = Command(sql, ("tag", tagId), ("target", id));
                if (await command.ExecuteNonQueryAsync() > 0 || !add)
                    return true;

                await using var exists = Command($"SELECT 1 FROM {source} WHERE {sourceColumn} = @target", ("target", id));
                return await exists.ExecuteScalarAsync() is not null;
            }
        }

        async Task<PersonalTagResponse> ReadTarget()
        {
            var video = request.Videos is [var guid] ? guid : Guid.Empty;
            var channel = request.Channels is [var accountId] ? accountId : 0;
            var fields = new string?[RuleFields.Length];
            if (video != Guid.Empty)
            {
                var media = database.Table("media.media");
                var metadata = database.Table("metadata.media_metadata");
                var accounts = database.Table("metadata.accounts");
                await using var command = Command($"""
                    SELECT a.id, m.title, m.description, a.account_name, a.account_handle, a.platform
                    FROM {media} v
                    LEFT JOIN {metadata} m ON m.media_guid = v.media_guid
                    LEFT JOIN {accounts} a ON a.id = m.account_id
                    WHERE v.media_guid = @video
                    """, ("video", video));
                await using var reader = await command.ExecuteReaderAsync();
                if (!await reader.ReadAsync())
                    return new("Video not found.", 404);
                channel = reader.IsDBNull(0) ? 0 : reader.GetInt64(0);
                for (var i = 0; i < fields.Length; i++)
                    fields[i] = reader.IsDBNull(i + 1) ? null : reader.GetString(i + 1);
            }

            var channelTags = channel > 0 ? await ReadAssignments("personal_tag_channels", "account_id", channel) : [];
            var manual = video == Guid.Empty ? channelTags : await ReadAssignments("personal_tag_videos", "media_guid", video);
            var automatic = video == Guid.Empty ? [] : (await ReadRules())
                .Where(rule =>
                {
                    var index = Array.IndexOf(RuleFields, rule.Field);
                    return index >= 0 && fields[index]?.Contains(rule.Pattern, StringComparison.OrdinalIgnoreCase) == true;
                })
                .Select(rule => rule.TagId).ToHashSet();
            var applied = (await ReadTags())
                .Select(tag => new AppliedPersonalTag(tag.Id, tag.Name, tag.Color, manual.Contains(tag.Id),
                    video != Guid.Empty && channelTags.Contains(tag.Id), automatic.Contains(tag.Id)))
                .Where(tag => tag.Manual || tag.Inherited || tag.Automatic).ToArray();
            return new(Applied: applied);
        }

        async Task<HashSet<string>> ReadAssignments(string table, string column, object id)
        {
            await using var command = Command($"SELECT tag_id FROM {Prefix}{table} WHERE owner_subject = @owner AND {column} = @target", ("target", id));
            await using var reader = await command.ExecuteReaderAsync();
            var ids = new HashSet<string>();
            while (await reader.ReadAsync())
                ids.Add(reader.GetString(0));
            return ids;
        }
    }
}
