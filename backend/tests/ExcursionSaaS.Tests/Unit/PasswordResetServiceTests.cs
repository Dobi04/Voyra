using ExcursionSaaS.Application.DTOs.AuthDTOs;
using ExcursionSaaS.Application.Interfaces;
using ExcursionSaaS.Application.Interfaces.Communication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.AuditLogs;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Security;
using NSubstitute;
using System.Text.RegularExpressions;

namespace ExcursionSaaS.Tests.Unit;

public class PasswordResetServiceTests
{
    private const string Email = "ana@example.test";
    private const string Code = "ABCD2345";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IUserCodeRepository _codes = Substitute.For<IUserCodeRepository>();
    private readonly IEmailQueue _emails = Substitute.For<IEmailQueue>();
    private readonly IAuditLogRepository _audit = Substitute.For<IAuditLogRepository>();
    private readonly PasswordHasher _hasher = new();
    private readonly User _user = new() { Id = 7, Name = "Ana", Username = "ana", Email = Email, PasswordHash = "old", SessionVersion = 3 };
    private readonly PasswordResetService _service;

    public PasswordResetServiceTests()
    {
        _users.FindByEmailAsync(Email).Returns(_user);
        _codes.TryConsumeAsync(Arg.Any<int>(), Arg.Any<string>()).Returns(true);
        _codes.TryUseAttemptAsync(Arg.Any<int>(), Arg.Any<int>()).Returns(true);
        _service = new PasswordResetService(_users, new UserCodeService(_users, _codes, _hasher), Substitute.For<IPasswordAttemptRepository>(), _hasher, _emails, _audit, Substitute.For<ICurrentUserService>(), TimeProvider.System);
    }

    private UserCode AddCode(Action<UserCode>? change = null)
    {
        var now = DateTime.UtcNow;
        var code = new UserCode
        {
            Id = 1, UserId = 7, CodeHash = _hasher.Hash(Code), ExpiresAt = now.AddMinutes(15),
            LastSentAt = now.AddMinutes(-2), PeriodStartedAt = now.AddMinutes(-2), SentCount = 1
        };
        change?.Invoke(code);
        _codes.FindAsync(7, UserCodePurpose.PasswordReset).Returns(code);
        return code;
    }

    private Task Request(string email = Email) => _service.RequestAsync(new ForgotPasswordDTO { Email = email });

    private Task Reset(string code = Code, string email = Email) =>
        _service.ResetAsync(new ResetPasswordDTO { Email = email, Code = code, NewPassword = "new-password" });

    private async Task AssertRefused(string code = Code, string email = Email)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Reset(code, email));
        Assert.Equal(PasswordResetService.InvalidCodeMessage, error.Message);
        Assert.Equal(("old", 3), (_user.PasswordHash, _user.SessionVersion));
        _emails.DidNotReceiveWithAnyArgs().Enqueue(default!);
    }

    [Fact]
    public async Task Request_emails_a_code_and_stores_only_its_hash()
    {
        UserCode? saved = null;
        QueuedEmail? email = null;
        await _codes.AddAsync(Arg.Do<UserCode>(c => saved = c));
        _emails.Enqueue(Arg.Do<QueuedEmail>(e => email = e));

        await Request();

        var code = Regex.Match(email!.HtmlBody, ">([2-9A-HJ-NP-Z]{8})</strong>").Groups[1].Value;
        Assert.Equal(Email, email.To);
        Assert.NotEqual(code, saved!.CodeHash);
        Assert.True(_hasher.Verify(code, saved.CodeHash));
        Assert.InRange(saved.ExpiresAt, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(15));
    }

    [Fact]
    public async Task Request_uses_the_stored_address()
    {
        // The database can treat a look-alike address as equal.
        _users.FindByEmailAsync("ána@example.test").Returns(_user);

        await Request("ána@example.test");

        _emails.Received(1).Enqueue(Arg.Is<QueuedEmail>(e => e.To == Email));
    }

    [Fact]
    public async Task Request_for_an_unknown_email_gives_the_same_answer_and_sends_nothing()
    {
        var unknown = await _service.RequestAsync(new ForgotPasswordDTO { Email = "nobody@example.test" });
        _emails.DidNotReceiveWithAnyArgs().Enqueue(default!);

        Assert.Equal(unknown.Message, (await _service.RequestAsync(new ForgotPasswordDTO { Email = Email })).Message);
    }

    [Theory]
    [InlineData(1, 30)]  // too soon
    [InlineData(5, 120)] // too many in this hour
    public async Task Request_is_silently_limited(int sent, int secondsSinceLast)
    {
        var code = AddCode(c => { c.SentCount = sent; c.LastSentAt = DateTime.UtcNow.AddSeconds(-secondsSinceLast); });
        var hash = code.CodeHash;

        await Request();

        Assert.Equal(hash, code.CodeHash);
        _emails.DidNotReceiveWithAnyArgs().Enqueue(default!);
    }

    [Fact]
    public async Task Request_starts_a_new_period_after_an_hour_and_replaces_the_code()
    {
        var code = AddCode(c => { c.SentCount = 5; c.Attempts = 5; c.PeriodStartedAt = DateTime.UtcNow.AddMinutes(-61); });
        var hash = code.CodeHash;

        await Request();

        Assert.NotEqual(hash, code.CodeHash);
        Assert.Equal((1, 0), (code.SentCount, code.Attempts));
    }

    [Theory]
    [InlineData("ABCD2345")]
    [InlineData(" abcd-2345 ")]
    public async Task Reset_changes_the_password_and_revokes_sessions(string typed)
    {
        AddCode();

        await Reset(typed);

        Assert.True(_hasher.Verify("new-password", _user.PasswordHash!));
        Assert.Equal(4, _user.SessionVersion);
        await _audit.Received(1).AddAsync(Arg.Is<AuditLog>(a =>
            a.Action == AuditAction.PasswordReset && a.UserId == 7 && a.OldValues == null && a.NewValues == null));
        _emails.Received(1).Enqueue(Arg.Is<QueuedEmail>(e => e.To == Email && !e.HtmlBody.Contains("new-password")));
    }

    [Fact]
    public async Task Reset_refuses_wrong_and_unknown_input()
    {
        await AssertRefused();
        AddCode();
        await AssertRefused("WRNG2345");
        await AssertRefused(email: "nobody@example.test");
    }

    [Fact]
    public async Task Reset_refuses_an_expired_code()
    {
        AddCode(c => c.ExpiresAt = DateTime.UtcNow.AddSeconds(-1));
        await AssertRefused();
    }

    [Fact]
    public async Task Reset_refuses_the_correct_code_without_attempts_left()
    {
        AddCode();
        _codes.TryUseAttemptAsync(1, UserCodeService.MaxAttempts).Returns(false);
        await AssertRefused();
    }

    [Fact]
    public async Task Reset_refuses_a_code_that_another_request_has_just_used()
    {
        AddCode();
        _codes.TryConsumeAsync(1, Arg.Any<string>()).Returns(false);
        await AssertRefused();
    }
}
