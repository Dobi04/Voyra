using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Accounts;
using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Security;
using NSubstitute;

namespace ExcursionSaaS.Tests.Unit;

public class AuthServiceTests
{
    private const string Email = "ana@example.test";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IJwtTokenGenerator _tokens = Substitute.For<IJwtTokenGenerator>();
    private readonly IPasswordHasher _hasher = Substitute.For<IPasswordHasher>();
    private readonly IEmailQueue _emails = Substitute.For<IEmailQueue>();
    private readonly IAuditLogRepository _audit = Substitute.For<IAuditLogRepository>();
    private readonly IMfaTokenService _mfaTokens = Substitute.For<IMfaTokenService>();
    private readonly ISecondFactorVerifier _secondFactor = Substitute.For<ISecondFactorVerifier>();
    private readonly IGoogleLinker _linker = Substitute.For<IGoogleLinker>();
    private readonly AuthService _service;

    public AuthServiceTests()
    {
        _hasher.Hash(Arg.Any<string>()).Returns(call => $"hash:{call.Arg<string>()}");
        // AuthService caches this hash in a static field that integration tests also use, so it must be real.
        _hasher.Hash("dummy-password-for-timing").Returns(new PasswordHasher().Hash("dummy-password-for-timing"));
        _hasher.Verify(Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => call.ArgAt<string>(1) == $"hash:{call.ArgAt<string>(0)}");
        _tokens.GenerateToken(Arg.Any<User>()).Returns(call => $"token:{call.Arg<User>().Role}");
        _service = new AuthService(_users, _tokens, _hasher, _emails, _audit, Substitute.For<ICurrentUserService>(),
            _mfaTokens, _secondFactor, _linker, Substitute.For<IAccountRestoreService>(), TimeProvider.System);
    }

    private User AddUser(Roles role = Roles.User, bool verified = true)
    {
        var user = new User { Id = 7, Username = "ana", Email = Email, PasswordHash = "hash:password1", Role = role, isEmailVerified = verified };
        _users.FindByIdAsync(7).Returns(user);
        _users.FindByUsernameAsync("ana").Returns(user);
        return user;
    }

    private PendingUserRegistration AddPending(Action<PendingUserRegistration>? change = null)
    {
        var pending = new PendingUserRegistration
        {
            Name = "Ana", Surname = "Anic", Username = "ana", Email = Email, PasswordHash = "hash:password1",
            VerificationCode = "123456",
            VerificationCodeExpiry = DateTime.UtcNow.AddMinutes(5),
            LastCodeSentAt = DateTime.UtcNow.AddMinutes(-2)
        };
        change?.Invoke(pending);
        _users.FindPendingByEmailAsync(Email).Returns(pending);
        return pending;
    }

    private static RegistrationDTO Registration() => new()
    {
        Name = "<b>Ana</b>", Surname = "Anic", Username = "ana", Email = Email, Password = "password1"
    };

    private void ShouldNotSendEmail() => _emails.DidNotReceiveWithAnyArgs().Enqueue(default!);

    [Fact]
    public async Task Login_with_mfa_returns_no_session_until_the_second_step()
    {
        var user = AddUser();
        user.MfaEnabledAt = DateTime.UtcNow;
        _mfaTokens.Generate(user).Returns("mfa");
        _mfaTokens.Read("mfa").Returns(new MfaTokenClaims(7, 0));

        var first = await _service.LoginAsync(new LogInDTO { Username = "ana", Password = "password1" });

        Assert.Equal((true, "mfa", "", ""), (first.MfaRequired, first.MfaToken, first.Token, first.Username));
        await _audit.DidNotReceiveWithAnyArgs().AddAsync(default!);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.LoginWithMfaAsync("mfa", "wrong"));
        _tokens.DidNotReceiveWithAnyArgs().GenerateToken(default!);

        _secondFactor.VerifyAsync(user, "123456", "Login", new FirstFactor.CheckedByLogin()).Returns(SecondFactor.AuthenticatorApp);
        Assert.Equal("token:User", (await _service.LoginWithMfaAsync("mfa", "123456")).Token);
        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a => a.Action == AuditAction.Login && a.UserId == 7));
    }

    [Fact]
    public async Task Second_step_refuses_a_revoked_token_or_an_account_without_mfa()
    {
        var user = AddUser();
        _mfaTokens.Read("mfa").Returns(new MfaTokenClaims(7, 0));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.LoginWithMfaAsync("mfa", "123456"));

        user.MfaEnabledAt = DateTime.UtcNow;
        user.SessionVersion = 1;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.LoginWithMfaAsync("mfa", "123456"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.LoginWithMfaAsync(null, "123456"));
        await _secondFactor.DidNotReceiveWithAnyArgs().VerifyAsync(default!, default!, default!, default!);
    }

    [Fact]
    public async Task Login_returns_token_and_audits_success()
    {
        AddUser(Roles.Admin);

        var result = await _service.LoginAsync(new LogInDTO { Username = "ana", Password = "password1" });

        Assert.Equal("token:Admin", result.Token);
        Assert.Equal("Admin", result.Role);
        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a => a.Action == AuditAction.Login && a.UserId == 7));
    }

    [Theory]
    [InlineData("ana", "wrong-password")]
    [InlineData("nobody", "password1")]
    public async Task Login_failure_does_not_reveal_whether_the_user_exists(string username, string password)
    {
        AddUser();

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.LoginAsync(new LogInDTO { Username = username, Password = password }));

        Assert.Equal("Wrong username or password", error.Message);
        _hasher.Received(1).Verify(password, Arg.Any<string>());
        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a => a.Action == AuditAction.LoginFailed));
    }

    /// <summary>The text of the dummy hash is in the public repository, so it must never work as a password.</summary>
    [Theory]
    [InlineData("dummy-password-for-timing")]
    [InlineData("password1")]
    public async Task An_account_without_a_password_is_refused_like_a_wrong_password(string password)
    {
        AddUser().PasswordHash = null;
        _hasher.Verify("dummy-password-for-timing", Arg.Any<string>()).Returns(true);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.LoginAsync(new LogInDTO { Username = "ana", Password = password }));

        Assert.Equal("Wrong username or password", error.Message);
        _hasher.Received(1).Verify(password, Arg.Is<string>(hash => hash.StartsWith("$2")));
        _tokens.DidNotReceiveWithAnyArgs().GenerateToken(default!);
        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a => a.Action == AuditAction.LoginFailed));
    }

    [Fact]
    public async Task Login_rejects_unverified_email()
    {
        AddUser(verified: false);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.LoginAsync(new LogInDTO { Username = "ana", Password = "password1" }));
        _tokens.DidNotReceiveWithAnyArgs().GenerateToken(default!);
    }

    [Fact]
    public async Task Login_audit_truncates_long_usernames_to_the_column_size()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.LoginAsync(new LogInDTO { Username = new string('x', 80), Password = "password1" }));

        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a => a.Username.Length == 50));
    }

    [Fact]
    public async Task Register_stores_a_hashed_pending_account_and_emails_the_code()
    {
        PendingUserRegistration? saved = null;
        await _users.AddPendingAsync(Arg.Do<PendingUserRegistration>(p => saved = p));

        await _service.RegisterAsync(Registration());

        Assert.NotNull(saved);
        Assert.Equal("hash:password1", saved.PasswordHash);
        Assert.Matches("^[0-9]{6}$", saved.VerificationCode);
        await _users.DidNotReceiveWithAnyArgs().Add(default!);
        _emails.Received(1).Enqueue(Arg.Is<QueuedEmail>(e =>
            e.To == Email && e.HtmlBody.Contains(saved.VerificationCode) && e.HtmlBody.Contains("&lt;b&gt;Ana")));
    }

    [Fact]
    public async Task Register_says_that_a_username_is_already_in_use()
    {
        AddUser();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.RegisterAsync(Registration()));

        Assert.Equal("This username is already in use.", error.Message);
        ShouldNotSendEmail();
    }

    [Fact]
    public async Task Register_gives_the_same_answer_for_an_existing_email()
    {
        var fresh = await _service.RegisterAsync(Registration());
        _emails.ClearReceivedCalls();
        _hasher.ClearReceivedCalls();
        _users.FindByEmailAsync(Email).Returns(new User { Id = 8, Username = "someone", Email = Email });

        var existing = await _service.RegisterAsync(Registration());

        Assert.Equal(fresh.Message, existing.Message);
        _hasher.Received(1).Hash("password1"); // The slow part runs here too, so the response time is similar.
        await _users.ReceivedWithAnyArgs(2).AddPendingAsync(default!); // The username is reserved in both cases.
        ShouldNotSendEmail();
    }

    [Fact]
    public async Task A_registration_that_only_reserves_a_username_sends_no_code_and_accepts_none()
    {
        AddPending();
        _users.FindByEmailAsync(Email).Returns(new User { Id = 8, Username = "someone", Email = Email });

        var resent = await _service.ResendVerificationCodeAsync(new ResendVerificationCodeDTO { Email = Email });
        var code = (await _users.FindPendingByEmailAsync(Email))!.VerificationCode;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEmailAsync(new VerifyEmailDto { Email = Email, Code = code }));

        Assert.Equal("A new code has been sent.", resent.Message);
        Assert.Equal("Invalid email or verification code", error.Message);
        await _users.DidNotReceiveWithAnyArgs().Add(default!);
        ShouldNotSendEmail();
    }

    [Fact]
    public async Task Register_does_not_replace_an_active_pending_registration()
    {
        AddPending();

        await _service.RegisterAsync(Registration());

        await _users.DidNotReceiveWithAnyArgs().RemovePendingAsync(default!);
        ShouldNotSendEmail();
    }

    [Fact]
    public async Task Register_replaces_an_expired_pending_registration()
    {
        var expired = AddPending(p => p.VerificationCodeExpiry = DateTime.UtcNow.AddMinutes(-1));

        await _service.RegisterAsync(Registration());

        await _users.Received(1).RemovePendingAsync(expired);
        await _users.ReceivedWithAnyArgs(1).AddPendingAsync(default!);
    }

    [Fact]
    public async Task Verify_creates_a_regular_verified_user()
    {
        var pending = AddPending();

        var result = await _service.VerifyEmailAsync(new VerifyEmailDto { Email = Email, Code = "123456" });

        Assert.Equal("User", result.Role);
        await _users.Received(1).Add(Arg.Is<User>(u => u.isEmailVerified && u.Role == Roles.User && u.PasswordHash == "hash:password1"));
        await _users.Received(1).RemovePendingAsync(pending);
    }

    [Theory]
    [InlineData("000000")]
    [InlineData("12345")]
    public async Task Verify_counts_wrong_codes(string code)
    {
        var pending = AddPending();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEmailAsync(new VerifyEmailDto { Email = Email, Code = code }));

        Assert.Equal(1, pending.FailedVerificationAttempts);
        await _users.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task Verify_blocks_the_correct_code_after_five_failures()
    {
        AddPending(p => p.FailedVerificationAttempts = 5);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEmailAsync(new VerifyEmailDto { Email = Email, Code = "123456" }));
        await _users.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task Verify_rejects_an_expired_code()
    {
        AddPending(p => p.VerificationCodeExpiry = DateTime.UtcNow.AddSeconds(-1));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.VerifyEmailAsync(new VerifyEmailDto { Email = Email, Code = "123456" }));
        Assert.Contains("expired", error.Message);
    }

    [Fact]
    public async Task Resend_issues_a_new_code_and_resets_failures()
    {
        var pending = AddPending(p => p.FailedVerificationAttempts = 3);

        await _service.ResendVerificationCodeAsync(new ResendVerificationCodeDTO { Email = Email });

        Assert.Equal(0, pending.FailedVerificationAttempts);
        Assert.Equal(1, pending.ResendCount);
        _emails.Received(1).Enqueue(Arg.Is<QueuedEmail>(e => e.To == Email && e.HtmlBody.Contains(pending.VerificationCode)));
    }

    public static TheoryData<int, int, int> BlockedResends => new()
    {
        { 5, 0, 120 }, // too many failed attempts
        { 0, 5, 120 }, // resend limit reached
        { 0, 0, 10 }   // requested again too soon
    };

    [Theory]
    [MemberData(nameof(BlockedResends))]
    public async Task Resend_is_silently_refused_when_limited(int failures, int resends, int secondsSinceLast)
    {
        AddPending(p =>
        {
            p.FailedVerificationAttempts = failures;
            p.ResendCount = resends;
            p.LastCodeSentAt = DateTime.UtcNow.AddSeconds(-secondsSinceLast);
        });
        var request = new ResendVerificationCodeDTO { Email = Email };

        var limited = await _service.ResendVerificationCodeAsync(request);
        var unknown = await _service.ResendVerificationCodeAsync(new ResendVerificationCodeDTO { Email = "nobody@example.test" });

        Assert.Equal(unknown.Message, limited.Message);
        ShouldNotSendEmail();
    }
}
