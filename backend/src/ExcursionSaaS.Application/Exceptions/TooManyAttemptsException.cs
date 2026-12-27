namespace ExcursionSaaS.Application.Exceptions;

/// <summary>A limit for one account was reached. Controllers return 429.</summary>
public class TooManyAttemptsException(string message) : Exception(message);
