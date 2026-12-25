namespace ExcursionSaaS.Domain.Enums.Users
{
    public enum Roles
    {
        Admin = 0,
        User = 1
        // 2 was Owner until RemoveGlobalOwnerRole. Older audit entries still contain it, so do not reuse it.
    }
}
