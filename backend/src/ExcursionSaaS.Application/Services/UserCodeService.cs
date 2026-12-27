using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using System.Security.Cryptography;

namespace ExcursionSaaS.Application.Services;

public class UserCodeService : IUserCodeService
{
    #region Constants and Constructor
    public const int CodeValidityMinutes = 15;
    public const int MaxAttempts = 5;
    public const int ResendIntervalSeconds = 60;
    public const int MaxCodesPerPeriod = 5;
    private const int PeriodHours = 1;

    public const string LimitMessage =
        "A code was sent recently. Wait a minute before asking for another. You can get up to 5 codes per hour.";

    // No characters that are easy to confuse, such as 0 and O or 1 and I.
    internal const string CodeAlphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const int CodeLength = 8;

    // A valid hash of a random value, checked when there is no usable code so that the response time is similar.
    private const string DummyHash = "$2a$11$Hl7VcetI4srr5uFYTvf/W.SWVO7uR2YPqWmW5L4I4pSVti47QIyWi";

    private readonly IUserRepository _userRepository;
    private readonly IUserCodeRepository _codeRepository;
    private readonly IPasswordHasher _passwordHasher;

    public UserCodeService(IUserRepository userRepository, IUserCodeRepository codeRepository, IPasswordHasher passwordHasher)
    {
        _userRepository = userRepository;
        _codeRepository = codeRepository;
        _passwordHasher = passwordHasher;
    }
    #endregion

    #region Public Methods
    public async Task<string?> IssueAsync(User? user, UserCodePurpose purpose)
    {
        // Hashing is slow, so it runs without a user too. Otherwise the response time would reveal accounts.
        var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
        var codeHash = _passwordHasher.Hash(code);
        if (user == null)
            return null;

        var now = DateTime.UtcNow;
        var userCode = await _codeRepository.FindAsync(user.Id, purpose);
        if (userCode == null)
        {
            userCode = new UserCode { UserId = user.Id, Purpose = purpose, PeriodStartedAt = now };
            await _codeRepository.AddAsync(userCode);
        }
        else if (now - userCode.PeriodStartedAt >= TimeSpan.FromHours(PeriodHours))
        {
            userCode.PeriodStartedAt = now;
            userCode.SentCount = 0;
        }
        else if (userCode.SentCount >= MaxCodesPerPeriod
            || now - userCode.LastSentAt < TimeSpan.FromSeconds(ResendIntervalSeconds))
        {
            return null;
        }

        userCode.CodeHash = codeHash;
        userCode.ExpiresAt = now.AddMinutes(CodeValidityMinutes);
        userCode.Attempts = 0;
        userCode.LastSentAt = now;
        userCode.SentCount++;
        await _userRepository.SaveChangesAsync();

        return code;
    }

    public async Task<bool> TryUseAsync(User? user, UserCodePurpose purpose, string code, bool otherChecksPassed = true)
    {
        var userCode = user == null ? null : await _codeRepository.FindAsync(user.Id, purpose);

        var isUsable = userCode != null
            && userCode.ExpiresAt > DateTime.UtcNow
            && await _codeRepository.TryUseAttemptAsync(userCode.Id, MaxAttempts);
        var isCorrect = _passwordHasher.Verify(Normalize(code), isUsable ? userCode!.CodeHash : DummyHash);

        return isUsable && isCorrect && otherChecksPassed
            && await _codeRepository.TryConsumeAsync(userCode!.Id, userCode.CodeHash);
    }
    #endregion

    #region Helpers
    /// <summary>Codes are typed by hand, so spaces, dashes and letter case do not matter.</summary>
    internal static string Normalize(string code) =>
        code.Replace(" ", string.Empty).Replace("-", string.Empty).ToUpperInvariant();
    #endregion
}
