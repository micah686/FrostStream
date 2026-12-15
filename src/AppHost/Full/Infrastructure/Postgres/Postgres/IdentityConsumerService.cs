using FrostStream.ApplicationContracts;
using Microsoft.Extensions.Logging;
using Npgsql;
using Shared.Messaging;

namespace DataBridge.Persistence.Postgres;

public sealed class IdentityConsumerService(
    IMessageBus bus, NpgsqlDataSource source, ILogger<IdentityConsumerService> logger)
    : SubscriptionBackgroundService
{
    protected override async Task RegisterSubscriptionsAsync(CancellationToken stoppingToken)
    {
        const string queue = "databridge-users";
        await SubscribeAsync<ResolveIdentityRequest>(bus, IdentitySubjects.Resolve,
            ctx => ReplyAsync(ctx, ctx.Message.Issuer, ctx.Message.ExternalSubject, false, stoppingToken),
            queue, stoppingToken);
        await SubscribeAsync<ReverseIdentityRequest>(bus, IdentitySubjects.Reverse,
            ctx => ReplyAsync(ctx, ctx.Message.Issuer, ctx.Message.SubjectId, true, stoppingToken),
            queue, stoppingToken);
    }

    private async Task ReplyAsync<T>(IMessageContext<T> context, string issuer, string key, bool reverse,
        CancellationToken ct)
    {
        string? value = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(issuer) && issuer.Length <= 512 &&
                !string.IsNullOrWhiteSpace(key) && key.Length <= 255)
                value = await LookupAsync(issuer, key, reverse, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Identity lookup failed.");
        }
        await context.RespondAsync(new IdentityResponse(value), ct);
    }

    private async Task<string?> LookupAsync(string issuer, string key, bool reverse, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("issuer", issuer);
        command.Parameters.AddWithValue("key", key);
        command.CommandText = reverse
            ? "SELECT external_sub FROM auth.external_identities WHERE issuer=@issuer AND subject_id=@key"
            : "SELECT subject_id FROM auth.external_identities WHERE issuer=@issuer AND external_sub=@key AND enabled";
        var result = await command.ExecuteScalarAsync(ct);
        if (!reverse && result is null)
        {
            // Import takes an exclusive row lock. A separate SELECT after ON CONFLICT sees
            // a concurrent winner's committed row even when the INSERT snapshot did not.
            var lookup = command.CommandText;
            command.CommandText = """
                INSERT INTO auth.external_identities(issuer, external_sub, subject_id, enabled)
                SELECT @issuer, @key, gen_random_uuid()::text, true
                FROM auth.identity_allocation WHERE singleton AND allowed FOR SHARE
                ON CONFLICT (issuer, external_sub) DO NOTHING
                """;
            await command.ExecuteNonQueryAsync(ct);
            command.CommandText = lookup;
            result = await command.ExecuteScalarAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return result as string;
    }
}
