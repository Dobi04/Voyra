using ExcursionSaaS.Infrastructure.Maintenance;

namespace ExcursionSaaS.Tests.Unit;

public class AccountMaintenanceSettingTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    public void The_job_runs_unless_it_is_turned_off(string? value, bool expected) =>
        Assert.Equal(expected, AccountMaintenanceJob.ReadIsEnabled(value));

    [Theory]
    [InlineData("0")]
    [InlineData("no")]
    [InlineData("off")]
    public void A_value_that_cannot_be_read_stops_the_api_instead_of_leaving_the_job_on(string value) =>
        Assert.Throws<InvalidOperationException>(() => AccountMaintenanceJob.ReadIsEnabled(value));
}
