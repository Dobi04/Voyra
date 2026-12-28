using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;

namespace ExcursionSaaS.Application.Services;

public class SessionValidator : ISessionValidator
{
    private readonly IUserRepository _userRepository;

    public SessionValidator(IUserRepository userRepository)
    {
        _userRepository = userRepository;
    }

    public async Task<ValidSession?> ValidateAsync(string? userId, string? sessionVersion)
    {
        if (!int.TryParse(userId, out var id)
            || !int.TryParse(sessionVersion, out var version)
            || await _userRepository.FindActiveSessionAsync(id, OrganisationRolePolicy.RolesBlockedWithoutMfa) is not { } session
            || session.Version != version)
            return null;

        return new ValidSession(session.Role, MfaPolicy.MustSetUp(session.Role, session.HasBlockingRole, session.HasMfa));
    }
}
