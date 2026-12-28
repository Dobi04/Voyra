using ExcursionSaaS.Application.Interfaces.Authentication;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;

namespace ExcursionSaaS.Application.Services;

public class IdentityConfirmationService : IIdentityConfirmationService
{
    #region Rules and Constructor
    /// <param name="Operation">The name in the audit log. Older entries contain it, so do not change it.</param>
    /// <param name="EmailPurpose">The code that the action needs when MFA is off.</param>
    /// <param name="AlwaysNeedsEmailCode">True when a Google confirmation alone is not enough without MFA.</param>
    private sealed record ActionRule(string Operation, UserCodePurpose? EmailPurpose, bool AlwaysNeedsEmailCode = false);

    private static readonly Dictionary<IdentityAction, ActionRule> Rules = new()
    {
        [IdentityAction.MfaSetup] = new("Setup", UserCodePurpose.MfaSetup, AlwaysNeedsEmailCode: true),
        // These three exist only while MFA is on, so they never use an emailed code.
        [IdentityAction.MfaReplaceApp] = new("ReplaceApp", null),
        [IdentityAction.MfaNewRecoveryCodes] = new("NewRecoveryCodes", null),
        [IdentityAction.MfaDisable] = new("Disable", null),
        [IdentityAction.GoogleConnect] = new("ConnectGoogle", UserCodePurpose.GoogleConnect),
        [IdentityAction.GoogleDisconnect] = new("DisconnectGoogle", UserCodePurpose.GoogleDisconnect),
        [IdentityAction.AccountDelete] = new("DeleteAccount", UserCodePurpose.AccountDelete)
    };

    private readonly IFirstFactorVerifier _firstFactorVerifier;
    private readonly ISecondFactorVerifier _secondFactorVerifier;
    private readonly IUserCodeService _codeService;

    public IdentityConfirmationService(
        IFirstFactorVerifier firstFactorVerifier,
        ISecondFactorVerifier secondFactorVerifier,
        IUserCodeService codeService)
    {
        _firstFactorVerifier = firstFactorVerifier;
        _secondFactorVerifier = secondFactorVerifier;
        _codeService = codeService;
    }
    #endregion

    #region Public Methods
    public async Task<bool> ConfirmAsync(User user, IdentityAction action, IdentityConfirmation confirmation)
    {
        var rule = Rules[action];
        var firstFactor = new FirstFactor.PasswordOrGoogle(action, confirmation.Password, confirmation.GoogleProof);
        var code = confirmation.Code ?? string.Empty;

        if (user.MfaEnabledAt != null)
            return await _secondFactorVerifier.VerifyAsync(user, code, rule.Operation, firstFactor) != null;

        if (user.PasswordHash == null && !rule.AlwaysNeedsEmailCode)
            return await _firstFactorVerifier.IsValidAsync(user, firstFactor) && await _firstFactorVerifier.TryUseAsync(user, firstFactor);

        // Never falls back to one factor when a new action has no code.
        var purpose = rule.EmailPurpose
            ?? throw new InvalidOperationException("Two-factor authentication is off.");
        var isFirstFactorValid = await _firstFactorVerifier.IsValidAsync(user, firstFactor);
        return await _codeService.TryUseAsync(user, purpose, code, isFirstFactorValid)
            && await _firstFactorVerifier.TryUseAsync(user, firstFactor);
    }
    #endregion
}
