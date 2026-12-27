using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExcursionSaaS.Infrastructure.Persistence.Configurations.Repositories
{
    public class GoogleTicketRepository : IGoogleTicketRepository
    {
        #region Constructor
        private readonly AppDbContext _appDbContext;

        public GoogleTicketRepository(AppDbContext appDbContext)
        {
            _appDbContext = appDbContext;
        }
        #endregion

        #region Repository Operations
        public async Task<bool> TryUseAsync(string id, DateTime expiresAt)
        {
            var isFirst = await _appDbContext.Database.ExecuteSqlAsync(
                $"INSERT IGNORE INTO `UsedGoogleTicket` (`Id`, `ExpiresAt`) VALUES ({id}, {expiresAt})") == 1;

            // Expired tickets are refused anyway, so they do not have to be remembered.
            var now = DateTime.UtcNow;
            await _appDbContext.UsedGoogleTickets.Where(t => t.ExpiresAt < now).ExecuteDeleteAsync();
            return isFirst;
        }

        public void UseWithNextSave(string id, DateTime expiresAt) =>
            _appDbContext.UsedGoogleTickets.Add(new UsedGoogleTicket { Id = id, ExpiresAt = expiresAt });
        #endregion
    }
}
