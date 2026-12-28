using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Maintenance;
using ExcursionSaaS.Infrastructure.Persistence;
using ExcursionSaaS.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;

namespace ExcursionSaaS.Tests.Integration;

/// <summary>Runs only when a MySQL server for tests is configured.</summary>
public static class TestDatabase
{
    public const string Variable = "VOYRA_TEST_MYSQL";
    public static string? ConnectionString => Environment.GetEnvironmentVariable(Variable);
    public static string? SkipReason => string.IsNullOrWhiteSpace(ConnectionString) ? $"Set {Variable} to run integration tests." : null;
}

public sealed class MySqlFactAttribute : FactAttribute
{
    public MySqlFactAttribute() => Skip = TestDatabase.SkipReason;
}

public sealed class MySqlTheoryAttribute : TheoryAttribute
{
    public MySqlTheoryAttribute() => Skip = TestDatabase.SkipReason;
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}

/// <summary>The clock of the API. It runs like the real one until a test stops it at a moment of its choice.</summary>
public sealed class TestClock : TimeProvider
{
    public DateTime? StoppedAt { get; set; }

    public override DateTimeOffset GetUtcNow() =>
        StoppedAt is { } moment ? new DateTimeOffset(DateTime.SpecifyKind(moment, DateTimeKind.Utc)) : base.GetUtcNow();
}

public sealed class FakeEmailSender : IEmailSender
{
    /// <summary>Every email, in the order of sending.</summary>
    public ConcurrentQueue<(string To, string Subject, string Body)> Sent { get; } = new();

    public ConcurrentDictionary<string, string> LastBody { get; } = new();

    /// <summary>Sending to these addresses fails, as if the mail server were down. The value counts the attempts.</summary>
    public ConcurrentDictionary<string, int> Failing { get; } = new();

    public Task SendEmailAsync(string toEmail, string subject, string htmlBody)
    {
        if (Failing.ContainsKey(toEmail))
        {
            Failing.AddOrUpdate(toEmail, 1, (_, attempts) => attempts + 1);
            throw new InvalidOperationException("The mail server is not available.");
        }

        LastBody[toEmail] = htmlBody;
        Sent.Enqueue((toEmail, subject, htmlBody));
        return Task.CompletedTask;
    }

    /// <summary>Emails are sent in the background, after the response.</summary>
    public async Task<string> WaitForAsync(string address, string expected)
    {
        await WaitUntilAsync(() => LastBody.TryGetValue(address, out var body) && body.Contains(expected),
            $"No email with '{expected}' arrived.");
        return LastBody[address];
    }

    /// <summary>Waits for this many emails with the subject, and returns the text of the last one.</summary>
    public async Task<string> WaitForSubjectAsync(string address, string subject, int count = 1)
    {
        await WaitUntilAsync(() => Count(address, subject) >= count, $"{count} emails '{subject}' did not arrive, only {Count(address, subject)}.");
        return Sent.Last(e => e.To == address && e.Subject == subject).Body;
    }

    public int Count(string address, string subject) => Sent.Count(e => e.To == address && e.Subject == subject);

    public Task WaitForFailureAsync(string address) =>
        WaitUntilAsync(() => Failing[address] > 0, "Nothing tried to send the email.");

    private static async Task WaitUntilAsync(Func<bool> condition, string error)
    {
        for (var i = 0; i < 100; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException(error);
    }
}

/// <summary>
/// Hosts the real API against a new, uniquely named database that is dropped afterwards.
/// Any database named in the connection string is ignored, so existing data is never touched.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string PublicUrl = "https://voyra.test";
    private const string ClientIpHeader = "X-Test-Client-Ip";
    private static int _counter;

    private readonly string _databaseName = $"voyra_test_{Guid.NewGuid():N}";
    private readonly string _uploads = Directory.CreateTempSubdirectory("voyra-tests-").FullName;

    public string LogoFolder => Path.Combine(_uploads, "logos");
    public FakeEmailSender Email { get; } = new();
    public FakeGoogle Google { get; } = new();
    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var connection = new MySqlConnectionStringBuilder(TestDatabase.ConnectionString!) { Database = _databaseName };

        // Not "Development", so a developer's local settings file is never loaded.
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", connection.ConnectionString);
        builder.UseSetting("Jwt:Key", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));
        builder.UseSetting("Jwt:Issuer", "tests");
        builder.UseSetting("Jwt:Audience", "tests");
        builder.UseSetting("Jwt:ExpirationMinutes", "10");
        builder.UseSetting("Mfa:EncryptionKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Uploads:Path", _uploads);
        builder.UseSetting("App:PublicUrl", PublicUrl);
        // Tests start the maintenance themselves, at the moment that they need.
        builder.UseSetting(AccountMaintenanceJob.EnabledSetting, "false");
        builder.UseSetting("Google:ClientId", FakeGoogle.ClientId);
        builder.UseSetting("Google:ClientSecret", FakeGoogle.ClientSecret);
        builder.UseSetting("Google:RedirectUri", FakeGoogle.RedirectUri);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailSender>(Email);
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton(new GoogleBackchannel(Google));
            services.AddSingleton<IStartupFilter, ClientIpFilter>();
        });
    }

    public async Task InitializeAsync()
    {
        if (TestDatabase.SkipReason != null) return;
        await WithDbAsync(db => db.Database.MigrateAsync());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        if (TestDatabase.SkipReason == null)
            await WithDbAsync(db => db.Database.EnsureDeletedAsync());
        await base.DisposeAsync();
        Directory.Delete(_uploads, recursive: true);
    }

    public async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>Each client gets its own IP address, and so its own rate limit.</summary>
    public HttpClient CreateApiClient()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var number = Interlocked.Increment(ref _counter);
        client.DefaultRequestHeaders.Add(ClientIpHeader, $"10.0.{number / 256}.{number % 256}");
        return client;
    }

    /// <summary>By default an administrator has MFA, because without it they could only set it up.</summary>
    public async Task<(HttpClient Client, User User)> SignInAsync(Roles role, bool? hasMfa = null)
    {
        var name = $"u{Guid.NewGuid():N}"[..20];
        var user = new User
        {
            Name = "Test", Surname = "User", Username = name, Email = $"{name}@example.test",
            PasswordHash = "unused", Role = role, isEmailVerified = true,
            MfaEnabledAt = hasMfa ?? MfaPolicy.IsRequired(role) ? DateTime.UtcNow : null
        };
        await WithDbAsync(async db => { db.Users.Add(user); await db.SaveChangesAsync(); });

        using var scope = Services.CreateScope();
        var token = scope.ServiceProvider.GetRequiredService<IJwtTokenGenerator>().GenerateToken(user);
        var client = CreateApiClient();
        client.DefaultRequestHeaders.Add("Cookie", $"authToken={token}");
        return (client, user);
    }

    private sealed class ClientIpFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, continuation) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[ClientIpHeader], out var address))
                    context.Connection.RemoteIpAddress = address;
                return continuation(context);
            });
            next(app);
        };
    }
}
