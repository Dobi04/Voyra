using ExcursionSaaS.Application.DTOs.AccountDTOs;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using ExcursionSaaS.Domain.Enums.Users;
using NSubstitute;

namespace ExcursionSaaS.Tests.Unit;

public class AccountServiceTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly AccountService _service;

    public AccountServiceTests() => _service = new AccountService(_users);

    [Fact]
    public async Task Update_trims_and_saves_the_names_only()
    {
        var user = new User { Id = 7, Name = "Ana", Surname = "Anic", Username = "ana", Email = "ana@example.test", PasswordHash = "hash", Role = Roles.Owner };
        _users.FindByIdAsync(7).Returns(user);

        var result = await _service.UpdateAccountAsync(7, new UpdateAccountDTO { Name = "  Mina ", Surname = " Minic  " });

        Assert.Equal(("Mina", "Minic"), (result.Name, result.Surname));
        Assert.Equal(("Mina", "Minic", "ana", "ana@example.test", "hash", Roles.Owner),
            (user.Name, user.Surname, user.Username, user.Email, user.PasswordHash, user.Role));
        await _users.Received(1).SaveChangesAsync();
    }

    [Fact]
    public async Task Missing_account_means_an_invalid_session()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.GetAccountAsync(7));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.UpdateAccountAsync(7, new UpdateAccountDTO { Name = "A", Surname = "B" }));
        await _users.DidNotReceive().SaveChangesAsync();
    }
}
