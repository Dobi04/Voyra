using ExcursionSaaS.Application.Emails;

namespace ExcursionSaaS.Tests.Unit;

public class VerificationEmailTests
{
    [Theory]
    [InlineData(false, "Confirm your email address")]
    [InlineData(true, "Here is your new code")]
    public void Shows_the_code_its_lifetime_and_the_matching_title(bool isResend, string title)
    {
        var html = VerificationEmail.BuildHtml("Ana", "012345", 5, isResend);

        Assert.Contains(">012345</strong>", html);
        Assert.Contains("5 minutes", html);
        Assert.Contains("Hello Ana,", html);
        Assert.Contains(title, html);
    }

    [Fact]
    public void Encodes_the_name()
    {
        var html = VerificationEmail.BuildHtml("<script>alert(1)</script>", "012345", 5);

        Assert.DoesNotContain("<script", html);
        Assert.Contains("&lt;script&gt;", html);
    }
}
