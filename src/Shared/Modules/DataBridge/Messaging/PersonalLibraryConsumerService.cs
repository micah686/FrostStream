using System.Text.Json;
using DataBridge.Persistence;
using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Logging;
using Shared.Messaging;

namespace DataBridge.Messaging;

public sealed class PersonalLibraryConsumerService(
    IMessageBus bus, ApplicationDatabase database, ILogger<PersonalLibraryConsumerService> logger) : SubscriptionBackgroundService
{
    private string Table => database.Provider == PersistenceProvider.Sqlite
        ? "metadata_personal_library" : "metadata.personal_library";

    protected override Task RegisterSubscriptionsAsync(CancellationToken stoppingToken) =>
        SubscribeAsync<PersonalLibraryRequest>(bus, PersonalLibraryRequest.Subject, HandleAsync, "databridge-personal-library", stoppingToken);

    private async Task HandleAsync(IMessageContext<PersonalLibraryRequest> context)
    {
        PersonalLibraryResponse response;
        try
        {
            response = await ExecuteAsync(context.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Personal library operation failed.");
            response = new(Error: "The personal library operation failed.", Status: 500);
        }
        await context.RespondAsync(response);
    }

    private async Task<PersonalLibraryResponse> ExecuteAsync(PersonalLibraryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Owner))
            return new(Error: "A profile is required.", Status: 401);

        await using var connection = await database.OpenConnectionAsync();
        if (request.Changes is null)
        {
            await using var command = ApplicationDbCommands.Create(connection,
                $"SELECT payload FROM {Table} WHERE owner_subject = @owner ORDER BY kind, entry_id");
            command.Parameters.AddWithValue("owner", request.Owner);
            await using var reader = await command.ExecuteReaderAsync();
            var entries = new List<PersonalLibraryEntry>();
            while (await reader.ReadAsync())
                entries.Add(JsonSerializer.Deserialize<PersonalLibraryEntry>(reader.GetString(0))!);
            return new(entries.ToArray());
        }

        await using var transaction = await connection.BeginTransactionAsync();
        // Consistent order keeps overlapping bulk updates from taking row locks in opposite orders.
        foreach (var change in request.Changes.OrderBy(x => x.Entry.Kind, StringComparer.Ordinal)
                     .ThenBy(x => x.Entry.Id, StringComparer.Ordinal))
        {
            var entry = change.Entry;
            var sql = change.Remove
                ? $"DELETE FROM {Table} WHERE owner_subject = @owner AND kind = @kind AND entry_id = @id"
                : $"""
                    INSERT INTO {Table} (owner_subject, kind, entry_id, payload)
                    VALUES (@owner, @kind, @id, @payload)
                    ON CONFLICT (owner_subject, kind, entry_id) DO UPDATE SET payload = excluded.payload
                    """;
            await using var command = ApplicationDbCommands.Create(connection, sql, transaction);
            command.Parameters.AddWithValue("owner", request.Owner);
            command.Parameters.AddWithValue("kind", entry.Kind);
            command.Parameters.AddWithValue("id", entry.Id);
            if (!change.Remove)
                command.Parameters.AddWithValue("payload", JsonSerializer.Serialize(entry));
            await command.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
        return new();
    }
}
