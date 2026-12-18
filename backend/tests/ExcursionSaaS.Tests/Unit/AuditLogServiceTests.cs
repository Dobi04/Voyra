using ExcursionSaaS.Application;
using ExcursionSaaS.Application.DTOs.AuditLogDTOs;
using ExcursionSaaS.Application.Interfaces.Repositories;
using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Entities;
using NSubstitute;

namespace ExcursionSaaS.Tests.Unit;

public class AuditLogServiceTests
{
    [Theory]
    [InlineData(0, 0, 1, PaginationConstants.DefaultPageSize)]
    [InlineData(2, int.MaxValue, 2, PaginationConstants.MaxPageSize)]
    public async Task Paging_is_clamped(int page, int size, int expectedPage, int expectedSize)
    {
        var repository = Substitute.For<IAuditLogRepository>();
        repository.GetPagedAsync(page: expectedPage, pageSize: expectedSize).Returns((new List<AuditLog> { new() { Id = 1 } }, 1));

        var result = await new AuditLogService(repository).GetAllAsync(new AuditLogFilterDTO { Page = page, PageSize = size });

        Assert.Equal((expectedPage, expectedSize, 1), (result.Page, result.PageSize, result.TotalPages));
        Assert.Single(result.Items);
    }
}
