using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Infrastructure.EmailVerification;

namespace ExcursionSaaS.Tests.Unit;

public class SmtpEmailSenderTests
{
    private static System.Net.Mail.MailMessage Create(string html)
        => SmtpEmailSender.CreateMessage("Voyra <no-reply@example.test>", "ana@example.test", "Subject", html);

    [Fact]
    public void Attaches_the_logo_that_the_verification_email_shows()
    {
        using var message = Create(VerificationEmail.BuildHtml("Ana", "012345", 5));

        var logo = Assert.Single(Assert.Single(message.AlternateViews).LinkedResources);
        Assert.Equal(EmailLogo.ContentId, logo.ContentId);
        Assert.InRange(logo.ContentStream.Length, 1, 60_000);
        Assert.Equal("Voyra", message.From!.DisplayName);
    }

    [Fact]
    public void Does_not_attach_the_logo_to_other_emails()
    {
        using var message = Create("<p>Hello</p>");

        Assert.Empty(Assert.Single(message.AlternateViews).LinkedResources);
    }
}
