using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Hangfire;
using Hangfire.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Training.Api.IntegrationTests.ApiFactory))]

namespace Training.Api.IntegrationTests;

/// <summary>
/// One running API for the whole test assembly, in the Testing environment.
/// It owns a throwaway PostgreSQL container and applies the migrations once before the first test.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // The same image compose runs: PostgreSQL with pgvector.
    private const string PostgresImage = "pgvector/pgvector:1.0.0-pg18";
    // Every company's database has its own connection pools (EF Core's and Marten's), in the shared app
    // and in each app a test starts next to it: a full run peaks near 240 connections on a fast machine
    // and passed 300 on CI's slower one, where more tests overlap. See docs/findings.md.
    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder(PostgresImage).WithCommand("-c", "max_connections=1000").Build();

    internal const string StorageAccessKey = "test-access-key";
    internal const string StorageSecretKey = "test-secret-key";

    // RustFS, the same S3-compatible storage compose runs.
    private readonly IContainer _storage = new ContainerBuilder("rustfs/rustfs:1.0.5")
        .WithEnvironment("RUSTFS_ACCESS_KEY", StorageAccessKey)
        .WithEnvironment("RUSTFS_SECRET_KEY", StorageSecretKey)
        .WithPortBinding(9000, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(9000).ForPath("/health")))
        .Build();

    private readonly string _uploadDirectory = Path.Combine(Path.GetTempPath(), $"Training-tests-uploads-{Guid.NewGuid():N}");

    /// <summary>The storage's address from the tests, which is also the address signed links use.</summary>
    internal string StorageUrl => $"http://{_storage.Hostname}:{_storage.GetMappedPublicPort(9000)}";

    public CapturedEmails Emails { get; } = new();

    /// <summary>Plays the payment provider's API.</summary>
    public FakeProviderApi BillingApi { get; } = new();

    // Set once this app is up. Apps that tests start from it (WithWebHostBuilder) then run no
    // background workers of their own (see WithoutDeliveryLoops and Jobs:RunServer), so they never
    // claim this app's work and stop in the middle of it, leaving it leased until the claim expires.
    private bool _started;

    private readonly Lock _deriving = new();

    // WebApplicationFactory keeps the apps started from it in a plain List, which test classes running
    // in parallel can corrupt by adding at once; a null left in it then fails DisposeAsync at the end.
    public new WebApplicationFactory<Program> WithWebHostBuilder(Action<IWebHostBuilder> configuration)
    {
        lock (_deriving)
        {
            return base.WithWebHostBuilder(configuration);
        }
    }

    public FakeLogCollector Logs => Services.GetFakeLogCollector();

    public async ValueTask InitializeAsync()
    {
        await _database.StartAsync();
        await _storage.StartAsync();

        // Starts the host, which applies the migrations.
        _ = Server;
        _started = true;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
        await _storage.DisposeAsync();
        if (Directory.Exists(_uploadDirectory))
        {
            Directory.Delete(_uploadDirectory, recursive: true);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("RateLimiting:Enabled", "false");
        builder.UseSetting("Api:UseHttpsRedirection", "false");
        builder.UseSetting("ConnectionStrings:Default", _database.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Storage:ServiceUrl", StorageUrl);
        builder.UseSetting("Storage:AccessKey", StorageAccessKey);
        builder.UseSetting("Storage:SecretKey", StorageSecretKey);
        builder.UseSetting("Storage:CreateBucket", "true");
        builder.UseSetting("Files:Tus:Directory", _uploadDirectory);
        // Test clips play for a few seconds; MediaTests.LongClip plays for longer than this.
        builder.UseSetting("Media:MaxDurationSeconds", "10");
        builder.UseSetting("Media:Preset", "ultrafast");
        builder.UseSetting("Jobs:MaxAttempts", "2");
        builder.UseSetting("Jobs:RetryDelaySeconds", "0");
        builder.UseSetting("Jobs:Dashboard", "true");
        builder.UseSetting("Jobs:PollIntervalSeconds", "1");
        builder.UseSetting("Jobs:RunServer", _started ? "false" : "true");
        builder.UseSetting("Email:Transport", "Log");
        builder.UseSetting("Email:FromAddress", "noreply@example.com");
        // Other tests never meet a plan's limits: the default plan in tests allows everything.
        builder.UseSetting("Billing:DefaultPlan", BillingTests.UnlimitedPlan);
        builder.UseSetting($"Billing:Plans:{BillingTests.UnlimitedPlan}:Name", "Unlimited");
        builder.UseSetting($"Billing:Plans:{BillingTests.UnlimitedPlan}:Features:0", PlanFeatures.Ai);
        builder.UseSetting($"Billing:Plans:{BillingTests.TinyPlan}:Name", "Tiny");
        builder.UseSetting($"Billing:Plans:{BillingTests.TinyPlan}:Limits:{Meters.Courses}", "2");
        builder.UseSetting($"Billing:Plans:{BillingTests.TinyPlan}:Limits:{Meters.Members}", "2");
        builder.UseSetting($"Billing:Plans:{BillingTests.TinyPlan}:Limits:{Meters.VideoStorage}", "0");
        builder.UseSetting($"Billing:Plans:{AssistantTests.OneQuestionPlan}:Name", "One question");
        builder.UseSetting($"Billing:Plans:{AssistantTests.OneQuestionPlan}:Features:0", PlanFeatures.Ai);
        builder.UseSetting($"Billing:Plans:{AssistantTests.OneQuestionPlan}:Limits:{Meters.Questions}", "1");
        builder.UseSetting("Billing:Stripe:SecretKey", "sk_test_fake");
        builder.UseSetting("Billing:Stripe:WebhookSecrets:0", StripeBillingTests.WebhookSecret);
        builder.UseSetting("Billing:Plans:team:StripePriceId", StripeBillingTests.ProPrice);
        // The fake model's price, so tests see costs: a millionth of the currency per input token, two per output token.
        builder.UseSetting($"Ai:Prices:{FakeChatClient.Model}:InputPerMillion", "1");
        builder.UseSetting($"Ai:Prices:{FakeChatClient.Model}:OutputPerMillion", "2");
        builder.UseSetting($"Ai:Prices:{FakeEmbeddingGenerator.Model}:InputPerMillion", "1");
        builder.UseSetting("Ai:Retrieval:IndexIntervalSeconds", "1");
        // The fake embeddings are cruder than a real model: a question sharing a few words with a lesson is further away.
        builder.UseSetting("Training:Assistant:MaxDistance", "0.8");
        builder.ConfigureLogging(logging => logging.AddFakeLogging());
        builder.ConfigureTestServices(services =>
        {
            // The model: a fake that answers at once and knows what it says (Ai/FakeAi.cs).
            services.AddKeyedSingleton<IChatClient>(AiSetup.ProviderKey, new FakeChatClient());
            services.AddKeyedSingleton<IEmbeddingGenerator<string, Embedding<float>>>(AiSetup.ProviderKey, new FakeEmbeddingGenerator());
            services.AddScoped<FlakyJob>();
            WithoutHangfireLogs(services);
            if (_started)
            {
                WithoutDeliveryLoops(services);
            }
            services.AddSingleton<IEmailTransport>(Emails);
            // The breached-password list, without the network (FakePwnedPasswords.Breached is on it).
            services.AddHttpClient(PwnedPasswords.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakePwnedPasswords());
            services.AddHttpClient(StripeBilling.ClientName).ConfigurePrimaryHttpMessageHandler(() => new FakeProviderApi.Handler(BillingApi));
        });
    }

    /// <summary>Removes the loops that claim outbox rows, for apps a test starts next to the shared one.</summary>
    private static void WithoutDeliveryLoops(IServiceCollection services)
    {
        Type[] loops =
        [
            typeof(RetrievalIndexLoop),
            typeof(RetrievalStartup),
        ];
        foreach (var loop in services.Where(service => service.ServiceType == typeof(IHostedService) && loops.Contains(service.ImplementationType)).ToList())
        {
            services.Remove(loop);
        }
    }

    /// <summary>
    /// Hangfire logs through a static that every app it starts replaces. An app a test starts would
    /// leave it on a disposed logger when it stops, so tests leave Hangfire's logs out.
    /// </summary>
    internal static void WithoutHangfireLogs(IServiceCollection services)
    {
        var hangfire = services.Single(service => service.ServiceType == typeof(IGlobalConfiguration));
        services.Replace(ServiceDescriptor.Singleton<IGlobalConfiguration>(provider =>
        {
            var configuration = (IGlobalConfiguration)hangfire.ImplementationFactory!(provider);
            configuration.UseLogProvider(new AspNetCoreLogProvider(NullLoggerFactory.Instance));
            return configuration;
        }));
    }
}
