using Shared.Secrets;
using FrostStream.Full.Security;
using Microsoft.Extensions.Hosting;
using FrostStream.Full.Infrastructure;

using WebAPI;
using WebAPI.Auth;
using NATS.Client.JetStream;
using Shared.Messaging;

namespace FrostStream.Full.WebAPI;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        if (args is ["--invalidate-auth-sessions", ..])
        {
            if (args is not [_, AuthSessionsTopology.BucketNameValue] ||
                string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("nats") ?? Environment.GetEnvironmentVariable("NATS__Url")))
                throw new InvalidOperationException("Supply the exact browser ticket bucket and an explicit NATS connection.");
            builder.AddFullMessaging(provisionTopology: false);
            await using var maintenance = builder.Build();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await BrowserSessionCutover.InvalidateAsync(maintenance.Services.GetRequiredService<INatsJSContext>(), timeout.Token);
            Console.WriteLine("FrostStream browser tickets and refresh leases cleared.");
            return;
        }

        builder.AddServiceDefaults();
        builder.AddFullMessaging(provisionTopology: false);
        builder.Services.AddOpenBaoSecretStore(builder.Configuration);
        builder.AddFullSecurity();
        builder.AddWebAPIModule();
        builder.AddFullBackupClient();
        builder.Services.AddHealthChecks().AddCheck<FullReadinessHealthCheck>("application-handlers");
        var app = builder.Build();
        app.MapWebAPIModule();
        app.MapDefaultEndpoints();
        await app.RunAsync();
    }
}
