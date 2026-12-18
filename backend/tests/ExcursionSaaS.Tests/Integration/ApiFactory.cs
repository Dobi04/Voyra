using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using System.Collections.Concurrent;
using System.Net;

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

public sealed class FakeEmailSender : IEmailSender
{
    public ConcurrentDictionary<string, string> LastBody { get; } = new();

    public Task SendEmailAsync(string toEmail, string subject, string htmlBody)
    {
        LastBody[toEmail] = htmlBody;
        return Task.CompletedTask;
    }
}

/// <summary>
/// Hosts the real API against a new, uniquely named database that is dropped afterwards.
/// Any database named in the connection string is ignored, so existing data is never touched.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string ClientIpHeader = "X-Test-Client-Ip";
    private static int _counter;

    private readonly string _databaseName = $"voyra_test_{Guid.NewGuid():N}";
    private readonly string _uploads = Directory.CreateTempSubdirectory("voyra-tests-").FullName;

    public FakeEmailSender Email { get; } = new();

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
        builder.UseSetting("Uploads:Path", _uploads);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailSender>(Email);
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
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var number = Interlocked.Increment(ref _counter);
        client.DefaultRequestHeaders.Add(ClientIpHeader, $"10.0.{number / 256}.{number % 256}");
        return client;
    }

    public async Task<(HttpClient Client, User User)> SignInAsync(Roles role)
    {
        var name = $"u{Guid.NewGuid():N}"[..20];
        var user = new User
        {
            Name = "Test", Surname = "User", Username = name, Email = $"{name}@example.test",
            PasswordHash = "unused", Role = role, isEmailVerified = true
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
