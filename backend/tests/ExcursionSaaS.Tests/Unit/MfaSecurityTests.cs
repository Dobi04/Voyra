using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Persistence;
using ExcursionSaaS.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OtpNet;
using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Cryptography;

namespace ExcursionSaaS.Tests.Unit;

public class MfaSecurityTests
{
    private static readonly byte[] Secret = RandomNumberGenerator.GetBytes(20);
    private static readonly User Ana = new() { Id = 7, Username = "ana", Email = "ana@example.test", Role = Roles.Admin, SessionVersion = 3 };

    private static IConfiguration Configuration(string key, string? value) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = new string('k', 32), ["Jwt:Issuer"] = "issuer", ["Jwt:Audience"] = "audience", ["Jwt:ExpirationMinutes"] = "30",
            [key] = value
        }).Build();

    private static SecretProtector Protector(string? key) =>
        new(Configuration("Mfa:EncryptionKey", key), NullLogger<SecretProtector>.Instance);

    private static string RandomKey(int length = 32) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(length));

    [Fact]
    public void Encrypted_secret_can_be_read_only_by_its_user_and_key()
    {
        var key = RandomKey();
        var data = Protector(key).Protect(Secret, 7);

        Assert.Equal(Secret, Protector(key).Unprotect(data, 7));
        Assert.Null(Protector(key).Unprotect(data, 8));
        Assert.Null(Protector(RandomKey()).Unprotect(data, 7));
        Assert.NotEqual(data, Protector(key).Protect(Secret, 7));
    }

    [Fact]
    public void Changed_data_is_refused()
    {
        var protector = Protector(RandomKey());
        var data = protector.Protect(Secret, 7);

        for (var i = 0; i < data.Length; i++)
        {
            var changed = (byte[])data.Clone();
            changed[i] ^= 1;
            Assert.Null(protector.Unprotect(changed, 7));
        }
        Assert.Null(protector.Unprotect([], 7));
        Assert.Null(protector.Unprotect(data[..29], 7));
    }

    public static TheoryData<string?> InvalidKeys => new() { null, "", " ", "replace-with-the-output-of-openssl-rand-base64-32", RandomKey(16), RandomKey(31), RandomKey(33) };

    [Theory]
    [MemberData(nameof(InvalidKeys))]
    public void The_api_does_not_start_without_a_valid_key(string? key)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=unused");
            builder.UseSetting("Jwt:Key", new string('k', 32));
            builder.UseSetting("Jwt:Issuer", "tests");
            builder.UseSetting("Jwt:Audience", "tests");
            builder.UseSetting("Uploads:Path", Path.GetTempPath());
            builder.UseSetting("Mfa:EncryptionKey", key);
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Mfa:EncryptionKey", error.ToString());
        if (!string.IsNullOrWhiteSpace(key))
            Assert.DoesNotContain(key, error.ToString());
    }

    [Fact]
    public void App_code_is_accepted_for_one_step_in_each_direction()
    {
        var service = new TotpService();
        var totp = new Totp(Secret);
        long? Find(int offset) => service.FindStep(Secret, totp.ComputeTotp(DateTime.UtcNow.AddSeconds(30 * offset)));

        Assert.NotNull(Find(0));
        Assert.NotNull(Find(1));
        Assert.Null(Find(-3));
        Assert.Null(Find(3));
        Assert.Null(service.FindStep(Secret, ""));
        Assert.Null(service.FindStep(Secret, "12345a"));
    }

    [Fact]
    public void App_uri_encodes_the_username()
    {
        var service = new TotpService();
        Assert.StartsWith("otpauth://totp/Voyra:a%26secret%3Dx%20b?secret=", service.GetUri(Secret, "a&secret=x b"));
        Assert.Equal(Secret, Base32Encoding.ToBytes(service.GetManualKey(Secret)));
    }

    [Fact]
    public void Login_token_lasts_five_minutes_and_is_not_interchangeable_with_a_session()
    {
        var configuration = Configuration("unused", null);
        var service = new MfaTokenService(configuration);
        var token = service.Generate(Ana);

        Assert.Equal(new MfaTokenClaims(7, 3), service.Read(token));
        Assert.Equal(new MfaTokenClaims(7, 3, true, "google-id"), service.Read(service.Generate(Ana, isGoogle: true, googleSubjectToConnect: "google-id")));
        Assert.InRange(new JwtSecurityTokenHandler().ReadJwtToken(token).ValidTo, DateTime.UtcNow.AddMinutes(4), DateTime.UtcNow.AddMinutes(5));
        Assert.Null(service.Read(new JwtTokenGenerator(configuration).GenerateToken(Ana)));
        Assert.Null(service.Read(token + "x"));
        Assert.Null(service.Read("not a token"));
        Assert.Null(service.Read(null));
        Assert.Null(new MfaTokenService(Configuration("Jwt:Key", new string('x', 32))).Read(token));
    }

    [Fact]
    public void Expired_login_token_is_refused()
    {
        var service = new MfaTokenService(Configuration("unused", null));
        var key = (Microsoft.IdentityModel.Tokens.SecurityKey)typeof(MfaTokenService).GetField("_key", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(service)!;
        string Create(DateTime expires)
        {
            var original = new JwtSecurityTokenHandler().ReadJwtToken(service.Generate(Ana));
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(original.Issuer, original.Audiences.Single(),
                original.Claims.Where(c => c.Type is "mfa_user" or ISessionValidator.VersionClaim), expires: expires,
                signingCredentials: new(key, "HS256")));
        }

        Assert.NotNull(service.Read(Create(DateTime.UtcNow.AddSeconds(30))));
        Assert.Null(service.Read(Create(DateTime.UtcNow.AddSeconds(-2))));
    }

    [Fact]
    public void Recovery_codes_are_random_and_their_hash_depends_on_the_user()
    {
        var codes = RecoveryCodes.Generate();

        Assert.Equal(10, codes.Distinct().Count());
        Assert.All(codes, code => Assert.Matches("^([2-9A-HJ-NP-Z]{4}-){3}[2-9A-HJ-NP-Z]{4}$", code));
        Assert.Equal(RecoveryCodes.Hash(codes[0], 7), RecoveryCodes.Hash($" {codes[0].ToLowerInvariant().Replace('-', ' ')}", 7));
        Assert.NotEqual(RecoveryCodes.Hash(codes[0], 7), RecoveryCodes.Hash(codes[0], 8));
    }

    [Fact]
    public void Every_role_requires_mfa_unless_it_is_exempt()
    {
        // Written by hand: a new role fails here until someone decides whether it needs MFA.
        var expected = new Dictionary<Roles, bool> { [Roles.Admin] = true, [Roles.User] = false };

        Assert.Equal(expected, Enum.GetValues<Roles>().ToDictionary(role => role, MfaPolicy.IsRequired));
        Assert.True(MfaPolicy.IsRequired((Roles)999)); // A role added later, without a decision.
    }

    /// <summary>MFA tables are not audited now. If someone adds them later, their secrets must already be masked.</summary>
    [Fact]
    public void Audit_values_mask_every_secret_column()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql("Server=unused", new MySqlServerVersion(new Version(8, 0, 0))).Options);
        var serialize = typeof(AuditSaveChangesInterceptor).GetMethod("SerializeValues", BindingFlags.NonPublic | BindingFlags.Static)!;
        object[] entities =
        [
            new User { Id = 1, PasswordHash = "secret-value", GoogleSubject = "secret-value" },
            new UserMfa { UserId = 1, Secret = [1, 2, 3], PendingSecret = [1, 2, 3] },
            new MfaRecoveryCode { Id = 1, UserId = 1, CodeHash = "secret-value" },
            new UserCode { Id = 1, UserId = 1, CodeHash = "secret-value" },
            new PendingUserRegistration { Id = 1, PasswordHash = "secret-value", VerificationCode = "secret-value" }
        ];

        foreach (var entity in entities)
        {
            var values = (string)serialize.Invoke(null, [db.Add(entity), false])!;
            Assert.Contains("***", values);
            Assert.DoesNotContain("secret-value", values);
            Assert.DoesNotContain(Convert.ToBase64String([1, 2, 3]), values);
        }
    }
}
