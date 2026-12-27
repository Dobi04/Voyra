namespace ExcursionSaaS.Domain.Enums.Organisations
{
    /// <summary>
    /// A person's place in one organisation. Stored by name, so never rename a value without a data migration.
    /// A new role also needs an entry in OrganisationRolePolicy; see docs/organisations.md.
    /// </summary>
    public enum OrganisationMemberRole
    {
        Owner = 0,
        Participant = 1,
        Driver = 2,
        Manager = 3,
        Organiser = 4,
        Guide = 5
    }
}
