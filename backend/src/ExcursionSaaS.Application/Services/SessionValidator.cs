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

    public async Task<bool> IsValidAsync(string? userId, string? sessionVersion) =>
        int.TryParse(userId, out var id)
        && int.TryParse(sessionVersion, out var version)
        && await _userRepository.GetActiveSessionVersionAsync(id) == version;
}
