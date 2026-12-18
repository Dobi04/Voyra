using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using ExcursionSaaS.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace ExcursionSaaS.Tests.Unit;

public class SecurityTests
{
    private static JwtTokenGenerator Generator(string? expiration) => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = new string('k', 32), ["Jwt:Issuer"] = "issuer", ["Jwt:Audience"] = "audience",
            ["Jwt:ExpirationMinutes"] = expiration
        }).Build());

    private static readonly User Ana = new() { Id = 7, Username = "ana", Email = "ana@example.test", Role = Roles.Owner };

    [Fact]
    public void Token_carries_identity_role_and_expiry()
    {
        var token = new JwtSecurityTokenHandler().ReadJwtToken(Generator("30").GenerateToken(Ana));

        Assert.Equal("7", token.Claims.Single(c => c.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal("Owner", token.Claims.Single(c => c.Type == ClaimTypes.Role).Value);
        Assert.Equal("issuer", token.Issuer);
        Assert.InRange(token.ValidTo, DateTime.UtcNow.AddMinutes(29), DateTime.UtcNow.AddMinutes(31));
    }

    [Fact]
    public void Token_requires_a_configured_expiry()
        => Assert.Throws<InvalidOperationException>(() => Generator(null).GenerateToken(Ana));

    [Fact]
    public void Password_hash_is_salted_and_verifiable()
    {
        var hasher = new PasswordHasher();
        var hash = hasher.Hash("password1");

        Assert.NotEqual(hash, hasher.Hash("password1"));
        Assert.True(hasher.Verify("password1", hash));
        Assert.False(hasher.Verify("password2", hash));
    }
}
