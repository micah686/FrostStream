using FluentStorage.Storage;
using Shared.Messaging;
using DataBridge.Persistence;
using Shared.Deployment;
using System.Net;
using System.Net.Http.Json;
using DataBridge.Data;
using DataBridge.Messaging;
using DataBridge.Search;
using Lite;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Quartz;
using Shared.Auth;
using Shared.Backups;
using WebAPI;
using YtDlpSharpLib.Provisioning;
using Shouldly;

namespace UnitTests.Deployment;

public sealed partial class LiteHostStartupTests
{
    private static WebApplicationBuilder Builder(string directory)
    {
        Quartz.Diagnostics.LogProvider.SetLogProvider(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Logging.ClearProviders();
        builder.Configuration["Persistence:Sqlite:Path"] = Path.Combine(directory, "test.db");
        builder.Configuration["Backup:Directory"] = Path.Combine(directory, "backups");
        builder.Configuration["Worker:IncomingRoot"] = Path.Combine(directory, "incoming");
        builder.ConfigureLiteHost();
        builder.AddServiceDefaults();
        builder.AddLiteModules();
        return builder;
    }

    private static void ReplaceDownloader(WebApplicationBuilder builder, Task<BinaryDownloadResult> completion,
        TaskCompletionSource? called = null)
    {
        var downloader = Substitute.For<IYtDlpBinaryDownloader>();
        downloader.DownloadAllAsync(Arg.Any<BinaryDownloadOptions?>(), Arg.Any<IProgress<BinaryDownloadProgress>?>(), Arg.Any<CancellationToken>())
            .Returns(_ => { called?.TrySetResult(); return completion; });
        builder.Services.Replace(ServiceDescriptor.Singleton(downloader));
    }

    [Test]
    public async Task Household_Public_Link_Requires_Password_And_Revokes_Existing_Browser_Tickets()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var builder = Builder(dir);
            ReplaceDownloader(builder, Task.FromResult(new BinaryDownloadResult()));
            var storage = Substitute.For<Shared.Storage.IStoreProvider>();
            var store = FluentStorage.StorageFactory.InMemory();
            await store.SetBytes("shared.mp4", "sample"u8.ToArray());
            storage.GetAsync("default", Arg.Any<CancellationToken>()).Returns(store);
            builder.Services.Replace(ServiceDescriptor.Singleton(storage));
            await using var app = builder.Build();
            app.Urls.Add("http://127.0.0.1:0");
            app.MapWebAPIModule();
            await app.InitializeApplicationAsync();
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var id = Guid.NewGuid();
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DataBridgeDbContext>();
                db.Media.Add(new() { MediaGuid=id });
                db.MediaContentIdVersions.Add(new() { MediaGuid=id, StoragePath="shared.mp4", StorageKey="default",
                    VersionNum=1, ContentHashXxh128=new string('b',32) });
                await db.SaveChangesAsync();
            }
            async Task<SocialResult> Manage(SocialInput input)
            {
                using var response = await client.PostAsJsonAsync("/api/household/manage",input);
                response.EnsureSuccessStatusCode();
                return (await response.Content.ReadFromJsonAsync<SocialResult>()).ShouldNotBeNull();
            }
            (await Manage(new("panel"))).Sharing.ShouldBeFalse();
            await Manage(new("settings",Enabled:true));
            var link = await Manage(new("share",Media:id,Minutes:30,Code:"test-password"));
            client.DefaultRequestHeaders.Add("X-Share",link.Secret);
            (await client.GetAsync("/api/household/open")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            client.DefaultRequestHeaders.Add("X-Password","test-password");
            var opened = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/household/open");
            var ticket = opened.GetProperty("id").GetString();
            var path = "/api/household/shared/" + ticket + "/0";
            (await client.GetStringAsync(path)).ShouldBe("sample");
            (await client.GetAsync(path+"?download=true")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
            await Manage(new("revoke",Code:ticket));
            (await client.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
            await Manage(new("pin",Text:"123456",Enabled:true));
            (await Manage(new("panel"))).Locked.ShouldBeTrue();
            (await client.PostAsJsonAsync("/api/household/unlock",new SocialInput("unlock",Text:"123456"))).EnsureSuccessStatusCode();
            (await Manage(new("panel"))).Locked.ShouldBeFalse();
            await app.StopAsync();
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir,true);
        }
    }

    [Test]
    public async Task Lite_Starts_All_Modules_Without_Removed_Infrastructure_And_Only_Serves_After_Initialization()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var builder = Builder(dir);
            var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ready = new TaskCompletionSource<BinaryDownloadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            ReplaceDownloader(builder, ready.Task, called);
            await using var app = builder.Build();
            app.Urls.Add("http://127.0.0.1:0");
            app.MapWebAPIModule();
            app.MapHealthChecks("/health").AllowAnonymous();
            await app.InitializeApplicationAsync(timeout.Token);
            var starting = app.StartAsync(timeout.Token);
            await called.Task.WaitAsync(timeout.Token);
            starting.IsCompleted.ShouldBeFalse();
            app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single().ShouldBe("http://127.0.0.1:0");
            app.Services.GetRequiredService<LiteReadinessState>().IsReady.ShouldBeFalse();
            app.Services.GetRequiredService<DownloadFlowStartupState>().IsReady.ShouldBeTrue();
            using (var scope = app.Services.CreateScope())
                scope.ServiceProvider.GetRequiredService<DataBridgeDbContext>().FrostStreamUsers.Single().DisplayName.ShouldBe("Admin");
            ready.TrySetResult(new BinaryDownloadResult());
            await starting.WaitAsync(timeout.Token);
            app.Services.GetRequiredService<LiteReadinessState>().IsReady.ShouldBeTrue();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            (await client.GetAsync("/health", timeout.Token)).StatusCode.ShouldBe(HttpStatusCode.OK);
            using var archive = await client.PostAsJsonAsync("/api/archive", new { action = "list" }, timeout.Token);
            archive.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var save = await client.PostAsJsonAsync("/api/archive", new { action = "save", key = "https://example.org/channel", rule = new { required = "Jazz" } }, timeout.Token);
            save.StatusCode.ShouldBe(HttpStatusCode.OK);
            using var me = await client.GetAsync("/api/auth/me", timeout.Token);
            me.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await me.Content.ReadAsStringAsync(timeout.Token)).ShouldContain("Admin");
            var capabilities = await client.GetFromJsonAsync<Shared.Deployment.SystemCapabilities>("/api/system/capabilities", timeout.Token);
            capabilities.ShouldNotBeNull().Backups.Full.ShouldBeTrue();
            capabilities.Backups.Verification.ShouldBeTrue();
            capabilities.Backups.Differential.ShouldBeFalse();
            capabilities.Backups.DeepVerification.ShouldBeFalse();
            capabilities.Backups.PointInTimeRecovery.ShouldBeFalse();
            var repository = await client.GetFromJsonAsync<global::WebAPI.Features.Backups.Models.BackupRepositoryResponse>("/api/global/backups", timeout.Token);
            repository.ShouldNotBeNull().DatabasePath.ShouldBe(Path.Combine(dir, "test.db"));
            repository.BackupDirectory.ShouldBe(Path.Combine(dir, "backups"));
            repository.KeyRingPath.ShouldBe(Path.Combine(dir, "test.db.keys"));
            await app.Services.GetRequiredService<Shared.Secrets.ISecretStore>().WriteAsync("host-backup-secret", new Dictionary<string, string> { ["value"] = "persisted-credential" }, timeout.Token);
            using var created = await client.PostAsJsonAsync("/api/global/backups", new CreateBackupJobRequest("http-snapshot", "full"), timeout.Token);
            created.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            var job = (await created.Content.ReadFromJsonAsync<BackupJobDto>(timeout.Token)).ShouldNotBeNull();
            job.Status.ShouldBe("completed");
            using var verified = await client.PostAsJsonAsync("/api/global/backups/verify", new VerifyBackupRequest(job.Label), timeout.Token);
            verified.StatusCode.ShouldBe(HttpStatusCode.Accepted);
            (await verified.Content.ReadFromJsonAsync<BackupJobDto>(timeout.Token)).ShouldNotBeNull().Kind.ShouldBe("verify-quick");
            using var unsupported = await client.PostAsJsonAsync("/api/global/backups", new CreateBackupJobRequest(null, "diff"), timeout.Token);
            unsupported.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await unsupported.Content.ReadAsStringAsync(timeout.Token)).ShouldContain("full SQLite snapshots only");
            using var deep = await client.PostAsJsonAsync("/api/global/backups/verify", new VerifyBackupRequest(job.Label, true), timeout.Token);
            deep.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await deep.Content.ReadAsStringAsync(timeout.Token)).ShouldContain("deep restore verification is not supported");
            using var unknown = await client.PostAsJsonAsync("/api/global/backups/verify", new VerifyBackupRequest("missing.sqlite"), timeout.Token);
            unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var jobs = (await client.GetFromJsonAsync<BackupJobDto[]>("/api/global/backups/jobs", timeout.Token)).ShouldNotBeNull();
            jobs.Length.ShouldBe(2);
            (await client.GetFromJsonAsync<BackupJobDto>($"/api/global/backups/jobs/{job.JobId}", timeout.Token)).ShouldNotBeNull().Label.ShouldBe(job.Label);
            using var unsupportedSchedule = await client.PostAsJsonAsync("/api/global/schedules", new
            {
                key = "unsupported-diff", taskType = "backup-diff", intervalSeconds = 3600, timezone = "UTC", enabled = true, catchupPolicy = "Coalesce"
            }, timeout.Token);
            unsupportedSchedule.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await unsupportedSchedule.Content.ReadAsStringAsync(timeout.Token)).ShouldContain("Differential backup schedules are not supported");
            var hosted = app.Services.GetServices<IHostedService>().ToList();
            app.Services.GetServices<ApplicationInitializationStep>().Count().ShouldBe(6);
            hosted.OfType<LiteRuntimeLifecycle>().Count().ShouldBe(1);
            var scheduler = await app.Services.GetRequiredService<ISchedulerFactory>().GetScheduler(timeout.Token);
            scheduler.Status.ShouldBe(SchedulerStatus.Running);
            (await scheduler.Exists(new JobKey("backup-full", "scheduled-tasks"), timeout.Token)).ShouldBeTrue();
            (await scheduler.Exists(new JobKey("backup-diff", "scheduled-tasks"), timeout.Token)).ShouldBeFalse();
            await app.Services.GetRequiredService<global::Scheduler.MaintenanceTasks.IBackupScheduler>()
                .QueueBackupAsync(new("backup-full", "backup-full", NodaTime.SystemClock.Instance.GetCurrentInstant(), "test-backup-full", 0, false), timeout.Token);
            var snapshots = (await client.GetFromJsonAsync<global::WebAPI.Features.Backups.Models.BackupRepositoryResponse>("/api/global/backups", timeout.Token)).ShouldNotBeNull();
            snapshots.Backups.Count.ShouldBe(2);
            snapshots.Backups.ShouldAllBe(snapshot => snapshot.KeyRingBackupPresent == true);
            // An incomplete recovery set reports 422 through the shared API, leaving live credentials intact.
            File.Delete(Path.Combine(dir, "backups", job.Label! + ".recovery.json"));
            using var incomplete = await client.PostAsJsonAsync("/api/global/backups/verify", new VerifyBackupRequest(job.Label), timeout.Token);
            incomplete.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            (await incomplete.Content.ReadAsStringAsync(timeout.Token)).ShouldContain("Preserve the current database and complete key ring");
            (await app.Services.GetRequiredService<Shared.Secrets.ISecretStore>().ReadAsync("host-backup-secret", timeout.Token)).ShouldNotBeNull()["value"].ShouldBe("persisted-credential");
            await app.StopAsync(timeout.Token);
            app.Services.GetRequiredService<LiteReadinessState>().IsReady.ShouldBeFalse();
            scheduler.Status.ShouldBe(SchedulerStatus.Shutdown);
        }
        finally
        {
            Quartz.Diagnostics.LogProvider.SetLogProvider(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    public async Task Failed_Required_Initialization_Prevents_Readiness_And_Quartz_Startup()
    {
        var dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var builder = Builder(dir);
            ReplaceDownloader(builder, Task.FromException<BinaryDownloadResult>(new InvalidOperationException("binary initialization failed")));
            await using var app = builder.Build();
            app.Urls.Add("http://127.0.0.1:0");
            await app.InitializeApplicationAsync(timeout.Token);
            await Should.ThrowAsync<InvalidOperationException>(() => app.StartAsync(timeout.Token));
            app.Services.GetRequiredService<LiteReadinessState>().IsReady.ShouldBeFalse();
            (await app.Services.GetRequiredService<ISchedulerFactory>().GetScheduler(timeout.Token)).Status.ShouldNotBe(SchedulerStatus.Running);
            await app.StopAsync(timeout.Token);
        }
        finally
        {
            Quartz.Diagnostics.LogProvider.SetLogProvider(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Test]
    public void Dedicated_Lite_Host_Defaults_To_SQLite_And_Rejects_Full_Or_Obsolete_Selector()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.ConfigureLiteHost();
        builder.Configuration["Deployment:Mode"].ShouldBe("Lite");
        PersistenceOptions.FromConfiguration(builder.Configuration, builder.Environment.ContentRootPath).Provider.ShouldBe(PersistenceProvider.Sqlite);
        builder.Configuration["Persistence:Sqlite:Enabled"] = "false";
        Should.Throw<InvalidOperationException>(() => builder.ConfigureLiteHost());
        builder.Configuration["Persistence:Sqlite:Enabled"] = null;
        builder.Configuration["Deployment:Mode"] = "Full";
        Should.Throw<InvalidOperationException>(() => builder.ConfigureLiteHost());
    }
}
