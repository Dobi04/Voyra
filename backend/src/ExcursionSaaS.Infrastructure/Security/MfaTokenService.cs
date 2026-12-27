using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace ExcursionSaaS.Infrastructure.Security
{
    public class MfaTokenService : IMfaTokenService
    {
        #region Constants and Constructor
        private const string UserClaim = "mfa_user";
        private const string MethodClaim = "mfa_method";
        private const string GoogleMethod = "google";
        private const string GoogleSubjectClaim = "mfa_google_subject";
        private const string KeyPurpose = "voyra-mfa-login";

        private readonly SymmetricSecurityKey _key;
        private readonly string _issuer;
        private readonly string _audience;

        public MfaTokenService(IConfiguration configuration)
        {
            var jwtKey = configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is not configured.");

            // A separate key, so that neither token can ever be accepted as the other one.
            _key = new SymmetricSecurityKey(HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(jwtKey),
                outputLength: 32, info: Encoding.UTF8.GetBytes(KeyPurpose)));
            _issuer = configuration["Jwt:Issuer"] ?? throw new InvalidOperationException("Jwt:Issuer is not configured.");
            _audience = $"{configuration["Jwt:Audience"]}:{KeyPurpose}";
        }
        #endregion

        #region Tokens
        public string Generate(User user, bool isGoogle = false, string? googleSubjectToConnect = null)
        {
            List<Claim> claims =
            [
                new Claim(UserClaim, user.Id.ToString()),
                new Claim(ISessionValidator.VersionClaim, user.SessionVersion.ToString())
            ];
            if (isGoogle)
                claims.Add(new Claim(MethodClaim, GoogleMethod));
            if (googleSubjectToConnect != null)
                claims.Add(new Claim(GoogleSubjectClaim, googleSubjectToConnect));

            var token = new JwtSecurityToken(
                issuer: _issuer,
                audience: _audience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(IMfaTokenService.ValidityMinutes),
                signingCredentials: new SigningCredentials(_key, SecurityAlgorithms.HmacSha256));

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        public MfaTokenClaims? Read(string? token)
        {
            if (string.IsNullOrEmpty(token))
                return null;

            try
            {
                var principal = new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
                {
                    ValidIssuer = _issuer,
                    ValidAudience = _audience,
                    IssuerSigningKey = _key,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.Zero
                }, out _);

                return int.TryParse(principal.FindFirst(UserClaim)?.Value, out var userId)
                    && int.TryParse(principal.FindFirst(ISessionValidator.VersionClaim)?.Value, out var sessionVersion)
                        ? new MfaTokenClaims(userId, sessionVersion,
                            principal.FindFirst(MethodClaim)?.Value == GoogleMethod, principal.FindFirst(GoogleSubjectClaim)?.Value)
                        : null;
            }
            catch (Exception exception) when (exception is SecurityTokenException or ArgumentException)
            {
                return null;
            }
        }
        #endregion
    }
}
