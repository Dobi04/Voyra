using ExcursionSaaS.Application.DTOs.GoogleDTOs;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using System.Net;

namespace ExcursionSaaS.Tests.Unit;

public class GoogleSecurityTests
{
    #region Tickets
    private static TicketProtector Protector(char key = 'k') => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = new string(key, 32) }).Build());

    private static GoogleProofTicket Proof(User user, IdentityAction action = IdentityAction.MfaDisable) =>
        GoogleProofTicket.Create(user.Id, user.SessionVersion, user.GoogleSubject!, action);

    [Fact]
    public void A_ticket_is_encrypted_and_refused_when_changed_expired_or_of_another_kind()
    {
        var ticket = GoogleFlowTicket.Create(GooglePurpose.Connect, "/account", 7, 3);
        var value = Protector().Protect(ticket);

        Assert.Equal(ticket, Protector().Unprotect<GoogleFlowTicket>(value));
        Assert.Matches("^[A-Za-z0-9_-]+$", value);
        Assert.Null(Protector().Unprotect<GoogleStepTicket>(value));
        Assert.Null(Protector().Unprotect<GoogleProofTicket>(value));
        Assert.Null(Protector('x').Unprotect<GoogleFlowTicket>(value));
        Assert.Null(Protector().Unprotect<GoogleFlowTicket>(Protector().Protect(ticket with { ExpiresAt = DateTime.UtcNow.AddSeconds(-1) })));
        foreach (var wrong in new[] { null, "", "!", "abcd", value[..40], (value[0] == 'A' ? "B" : "A") + value[1..] })
            Assert.Null(Protector().Unprotect<GoogleFlowTicket>(wrong));
    }

    [Fact]
    public void Tickets_live_ten_minutes_and_a_confirmation_five()
    {
        void AssertMinutes(int minutes, ITicket ticket) =>
            Assert.InRange(ticket.ExpiresAt, DateTime.UtcNow.AddMinutes(minutes).AddSeconds(-5), DateTime.UtcNow.AddMinutes(minutes));

        AssertMinutes(10, GoogleFlowTicket.Create(GooglePurpose.SignIn, "/"));
        AssertMinutes(10, GoogleStepTicket.Create(GoogleStep.Error, "/"));
        AssertMinutes(5, GoogleProofTicket.Create(1, 1, "sub", IdentityAction.MfaSetup));
    }
    #endregion

    #region Confirming Identity
    private readonly IGoogleTicketRepository _tickets = Substitute.For<IGoogleTicketRepository>();
    private readonly IUserCodeService _codes = Substitute.For<IUserCodeService>();
    private readonly ISecondFactorVerifier _secondFactor = Substitute.For<ISecondFactorVerifier>();

    private static User WithPassword() => new() { Id = 7, PasswordHash = new PasswordHasher().Hash("password1"), GoogleSubject = "sub", SessionVersion = 3 };
    private static User WithoutPassword() => new() { Id = 7, GoogleSubject = "sub", SessionVersion = 3 };

    private FirstFactorVerifier FirstFactorVerifier()
    {
        _tickets.TryUseAsync(default!, default).ReturnsForAnyArgs(true, false);
        return new FirstFactorVerifier(new PasswordHasher(), Protector(), _tickets);
    }

    [Fact]
    public async Task An_account_with_a_password_never_passes_without_it()
    {
        var user = WithPassword();
        var proof = Protector().Protect(Proof(user));
        Task<bool> Check(string? password) => FirstFactorVerifier().IsValidAsync(user, new FirstFactor.PasswordOrGoogle(IdentityAction.MfaDisable, password, proof));

        Assert.True(await Check("password1"));
        Assert.False(await Check(null));
        Assert.False(await Check(""));
        Assert.False(await Check("wrong"));
    }

    [Fact]
    public async Task An_account_without_a_password_never_passes_without_a_google_confirmation()
    {
        var user = WithoutPassword();
        var verifier = FirstFactorVerifier();
        Task<bool> Check(GoogleProofTicket? proof) => verifier.IsValidAsync(user,
            new FirstFactor.PasswordOrGoogle(IdentityAction.MfaDisable, "password1", proof == null ? null : Protector().Protect(proof)));

        Assert.True(await Check(Proof(user)));
        Assert.False(await Check(null));
        Assert.False(await Check(Proof(user) with { UserId = 8 }));
        Assert.False(await Check(Proof(user) with { SessionVersion = 2 }));
        Assert.False(await Check(Proof(user) with { Subject = "other" }));
        Assert.False(await Check(Proof(user, IdentityAction.MfaReplaceApp)));
        Assert.False(await Check(Proof(user) with { ExpiresAt = DateTime.UtcNow.AddSeconds(-1) }));

        var factor = new FirstFactor.PasswordOrGoogle(IdentityAction.MfaDisable, null, Protector().Protect(Proof(user)));
        Assert.True(await verifier.TryUseAsync(user, factor));
        Assert.False(await verifier.TryUseAsync(user, factor));
    }

    /// <summary>Issues 27 and 29 add their own actions. This fails until each of them has a rule.</summary>
    [Fact]
    public async Task Every_action_has_a_rule_and_never_passes_with_one_factor()
    {
        var service = new IdentityConfirmationService(FirstFactorVerifier(), _secondFactor, _codes);

        foreach (var action in Enum.GetValues<IdentityAction>())
        {
            // No code is right, so the password alone must not be enough.
            try { Assert.False(await service.ConfirmAsync(WithPassword(), action, new("password1", "code", null))); }
            catch (InvalidOperationException) { } // The action exists only with MFA.

            var withMfa = WithPassword();
            withMfa.MfaEnabledAt = DateTime.UtcNow;
            Assert.False(await service.ConfirmAsync(withMfa, action, new("password1", "code", null)));
            await _secondFactor.Received().VerifyAsync(withMfa, "code", Arg.Any<string>(), new FirstFactor.PasswordOrGoogle(action, "password1", null));
        }
    }
    #endregion

    #region Configuration
    private static WebApplicationFactory<Program> Api(string? id, string? secret, string? address) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=unused");
        builder.UseSetting("Jwt:Key", new string('k', 32));
        builder.UseSetting("Jwt:Issuer", "tests");
        builder.UseSetting("Jwt:Audience", "tests");
        builder.UseSetting("Uploads:Path", Path.GetTempPath());
        builder.UseSetting("Mfa:EncryptionKey", Convert.ToBase64String(new byte[32]));
        builder.UseSetting("Google:ClientId", id);
        builder.UseSetting("Google:ClientSecret", secret);
        builder.UseSetting("Google:RedirectUri", address);
    });

    private const string Address = "http://localhost:5173/api/Auth/google/callback";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Without_configuration_the_api_works_and_google_is_off(string? empty)
    {
        await using var factory = Api(empty, empty, empty);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        Assert.Contains("\"isEnabled\":false", await client.GetStringAsync("/api/Auth/google"));
        var start = await client.PostAsync("/api/Auth/google/start", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, start.StatusCode);
    }

    [Theory]
    [InlineData("id", null, null, "Google:ClientSecret, Google:RedirectUri")]
    [InlineData(null, "very-secret", Address, "Google:ClientId")]
    [InlineData("id", "very-secret", " ", "Google:RedirectUri")]
    [InlineData("id", "very-secret", "http://example.com/api/Auth/google/callback", "Google:RedirectUri")]
    [InlineData("id", "very-secret", "https://example.com/other", "Google:RedirectUri")]
    [InlineData("id", "very-secret", "/api/Auth/google/callback", "Google:RedirectUri")]
    public void The_api_does_not_start_with_a_partial_or_wrong_configuration(string? id, string? secret, string? address, string expected)
    {
        using var factory = Api(id, secret, address);
        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains(expected, error.ToString());
        Assert.DoesNotContain("very-secret", error.ToString());
    }

    [Theory]
    [InlineData(Address)]
    [InlineData("http://localhost:8080/api/Auth/google/callback")]
    [InlineData("https://voyra.example/api/Auth/google/callback")]
    public async Task A_complete_configuration_turns_google_on(string address)
    {
        await using var factory = Api("id", "very-secret", address);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Contains("\"isEnabled\":true", await client.GetStringAsync("/api/Auth/google"));
    }
    #endregion
}
