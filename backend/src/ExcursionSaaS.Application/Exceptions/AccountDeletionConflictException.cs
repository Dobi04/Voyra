namespace ExcursionSaaS.Application.Exceptions;

/// <summary>The account cannot be deleted now, or no longer with the choices that the user made.</summary>
public class AccountDeletionConflictException(string message) : Exception(message);
