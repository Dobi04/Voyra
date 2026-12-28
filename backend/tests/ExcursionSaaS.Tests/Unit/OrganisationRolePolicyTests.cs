using ExcursionSaaS.Application.Services;
using ExcursionSaaS.Domain.Enums.Organisations;

namespace ExcursionSaaS.Tests.Unit;

public class OrganisationRolePolicyTests
{
    [Fact]
    public void Every_role_has_rights_a_description_and_an_mfa_decision()
    {
        foreach (var role in Enum.GetValues<OrganisationMemberRole>())
        {
            Assert.True(OrganisationRolePolicy.Rules.ContainsKey(role), $"Add {role} to OrganisationRolePolicy.Rules. See docs/organisations.md.");
            Assert.False(string.IsNullOrWhiteSpace(OrganisationRolePolicy.Rules[role].Description), $"{role} needs a description.");
        }

        // Written out, so a new role needs a conscious decision about MFA here too.
        var decisions = new Dictionary<OrganisationMemberRole, MfaRequirement>
        {
            [OrganisationMemberRole.Owner] = MfaRequirement.ForApplication, [OrganisationMemberRole.Participant] = MfaRequirement.None,
            [OrganisationMemberRole.Driver] = MfaRequirement.None, [OrganisationMemberRole.Manager] = MfaRequirement.ForRights,
            [OrganisationMemberRole.Organiser] = MfaRequirement.None, [OrganisationMemberRole.Guide] = MfaRequirement.None
        };
        Assert.Equal(decisions.OrderBy(d => d.Key), OrganisationRolePolicy.Rules.Select(r => KeyValuePair.Create(r.Key, r.Value.Mfa)).OrderBy(d => d.Key));
    }

    [Fact]
    public void Someone_can_assign_every_role_except_owner()
    {
        var assignable = OrganisationRolePolicy.Rules.Values.SelectMany(r => r.AssignableRoles).ToHashSet();
        var missing = Enum.GetValues<OrganisationMemberRole>().Where(r => !assignable.Contains(r));
        Assert.Equal([OrganisationMemberRole.Owner], missing);
    }

    [Fact]
    public void Nobody_assigns_a_role_with_more_rights_than_their_own()
    {
        foreach (var rules in OrganisationRolePolicy.Rules.Values.Append(OrganisationRolePolicy.Administrator))
        {
            Assert.All(rules.AssignableRoles, role => Assert.Subset(rules.Actions.ToHashSet(), OrganisationRolePolicy.For(role).Actions.ToHashSet()));
            Assert.Equal(rules.Can(OrganisationAction.AssignRoles), rules.AssignableRoles.Count > 0);
            Assert.Equal(rules.Can(OrganisationAction.RemoveMembers), rules.RemovableRoles.Count > 0);
            Assert.DoesNotContain(OrganisationMemberRole.Owner, rules.RemovableRoles);
        }
    }

    [Fact]
    public void A_role_without_a_decision_has_no_rights_and_requires_mfa()
    {
        var rules = OrganisationRolePolicy.For((OrganisationMemberRole)999);
        Assert.True(rules.RequiresMfa);
        Assert.Empty(rules.Actions);
    }

    [Fact]
    public void A_role_that_waits_for_mfa_has_the_rights_of_a_participant()
    {
        Assert.Empty(OrganisationRolePolicy.GetEffective(OrganisationMemberRole.Manager, hasMfa: false).Actions);
        Assert.NotEmpty(OrganisationRolePolicy.GetEffective(OrganisationMemberRole.Manager, hasMfa: true).Actions);
    }
}
