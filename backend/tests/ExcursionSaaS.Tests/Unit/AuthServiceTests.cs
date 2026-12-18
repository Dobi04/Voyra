using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.DTOs.EmailVerificationDTOs;
using ExcursionSaaS.Application.Interfaces;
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
    private readonly IEmailSender _email = Substitute.For<IEmailSender>();
    private readonly IAuditLogRepository _audit = Substitute.For<IAuditLogRepository>();
    private readonly AuthService _service;

    public AuthServiceTests()
    {
        _hasher.Hash(Arg.Any<string>()).Returns(call => $"hash:{call.Arg<string>()}");
        // AuthService caches this hash in a static field that integration tests also use, so it must be real.
        _hasher.Hash("dummy-password-for-timing").Returns(new PasswordHasher().Hash("dummy-password-for-timing"));
        _hasher.Verify(Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => call.ArgAt<string>(1) == $"hash:{call.ArgAt<string>(0)}");
        _tokens.GenerateToken(Arg.Any<User>()).Returns(call => $"token:{call.Arg<User>().Role}");
        _service = new AuthService(_users, _tokens, _hasher, _email, _audit, Substitute.For<ICurrentUserService>());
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

    private Task ShouldNotSendEmail() => _email.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!);

    [Fact]
    public async Task Login_returns_token_and_audits_success()
    {
        AddUser(Roles.Owner);

        var result = await _service.LoginAsync(new LogInDTO { Username = "ana", Password = "password1" });

        Assert.Equal("token:Owner", result.Token);
        Assert.Equal("Owner", result.Role);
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
        await _email.Received(1).SendEmailAsync(Email, Arg.Any<string>(),
            Arg.Is<string>(body => body.Contains(saved.VerificationCode) && body.Contains("&lt;b&gt;Ana")));
    }

    [Fact]
    public async Task Register_gives_the_same_answer_for_an_existing_account()
    {
        var fresh = await _service.RegisterAsync(Registration());
        _email.ClearReceivedCalls();
        AddUser();

        var existing = await _service.RegisterAsync(Registration());

        Assert.Equal(fresh.Message, existing.Message);
        await ShouldNotSendEmail();
    }

    [Fact]
    public async Task Register_does_not_replace_an_active_pending_registration()
    {
        AddPending();

        await _service.RegisterAsync(Registration());

        await _users.DidNotReceiveWithAnyArgs().RemovePendingAsync(default!);
        await ShouldNotSendEmail();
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
        await _email.Received(1).SendEmailAsync(Email, Arg.Any<string>(), Arg.Is<string>(b => b.Contains(pending.VerificationCode)));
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
        await ShouldNotSendEmail();
    }

    [Theory]
    [InlineData(Roles.User, "Owner", Roles.Owner)]
    [InlineData(Roles.Owner, "user", Roles.User)]
    public async Task ChangeRole_switches_between_user_and_owner(Roles current, string requested, Roles expected)
    {
        var user = AddUser(current);

        var result = await _service.ChangeRoleAsync(7, requested);

        Assert.Equal(expected, user.Role);
        Assert.Equal($"token:{expected}", result.Token);
    }

    [Theory]
    [InlineData(Roles.User, "Admin")]
    [InlineData(Roles.Owner, "admin")]
    [InlineData(Roles.User, "0")]
    [InlineData(Roles.User, " Admin ")]
    [InlineData(Roles.User, "User,Admin")]
    [InlineData(Roles.User, "99")]
    [InlineData(Roles.User, "Nonsense")]
    public async Task ChangeRole_never_grants_admin_or_unknown_roles(Roles current, string requested)
    {
        var user = AddUser(current);

        try { await _service.ChangeRoleAsync(7, requested); }
        catch (InvalidOperationException) { }

        Assert.NotEqual(Roles.Admin, user.Role);
        Assert.True(Enum.IsDefined(user.Role));
    }

    [Fact]
    public async Task ChangeRole_does_not_let_an_admin_demote_themselves()
    {
        var admin = AddUser(Roles.Admin);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ChangeRoleAsync(7, "User"));
        Assert.Equal(Roles.Admin, admin.Role);
    }
}
