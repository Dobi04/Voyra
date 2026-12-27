using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Interfaces.Security;
using ExcursionSaaS.Domain.Entities;

namespace ExcursionSaaS.Application.Services;

public class FirstFactorVerifier : IFirstFactorVerifier
{
    #region Constructor
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITicketProtector _ticketProtector;
    private readonly IGoogleTicketRepository _ticketRepository;

    public FirstFactorVerifier(IPasswordHasher passwordHasher, ITicketProtector ticketProtector, IGoogleTicketRepository ticketRepository)
    {
        _passwordHasher = passwordHasher;
        _ticketProtector = ticketProtector;
        _ticketRepository = ticketRepository;
    }
    #endregion

    #region Public Methods
    public Task<bool> IsValidAsync(User user, FirstFactor factor) => Task.FromResult(factor switch
    {
        FirstFactor.CheckedByLogin => true,
        // The account decides which one is needed, never the request.
        FirstFactor.PasswordOrGoogle confirmation when user.PasswordHash != null =>
            !string.IsNullOrEmpty(confirmation.Password) && _passwordHasher.Verify(confirmation.Password, user.PasswordHash),
        FirstFactor.PasswordOrGoogle confirmation => FindProof(user, confirmation) != null,
        _ => false
    });

    public async Task<bool> TryUseAsync(User user, FirstFactor factor)
    {
        if (factor is not FirstFactor.PasswordOrGoogle confirmation || user.PasswordHash != null)
            return true;

        var proof = FindProof(user, confirmation);
        return proof != null && await _ticketRepository.TryUseAsync(proof.Id, proof.ExpiresAt);
    }
    #endregion

    #region Helpers
    private GoogleProofTicket? FindProof(User user, FirstFactor.PasswordOrGoogle confirmation)
    {
        var proof = _ticketProtector.Unprotect<GoogleProofTicket>(confirmation.GoogleProof);
        return proof != null
            && proof.UserId == user.Id
            && proof.SessionVersion == user.SessionVersion
            && proof.Subject == user.GoogleSubject
            && proof.Action == confirmation.Action
                ? proof
                : null;
    }
    #endregion
}
