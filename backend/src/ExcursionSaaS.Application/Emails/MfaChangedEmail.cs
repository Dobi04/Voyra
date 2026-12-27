namespace ExcursionSaaS.Application.Emails;

public enum MfaChange
{
    Enabled,
    Disabled,
    AppReplaced,
    RecoveryCodesCreated
}

/// <summary>Tells the user about a change to two-factor authentication, in case someone else made it.</summary>
public static class MfaChangedEmail
{
    public static string Subject(MfaChange change) => change switch
    {
        MfaChange.Enabled => "Two-factor authentication is on",
        MfaChange.Disabled => "Two-factor authentication is off",
        MfaChange.AppReplaced => "Your authenticator app was replaced",
        MfaChange.RecoveryCodesCreated => "You have new recovery codes",
        _ => throw new ArgumentOutOfRangeException(nameof(change))
    };

    public static string BuildHtml(MfaChange change, string name)
    {
        var (intro, note) = change switch
        {
            MfaChange.Enabled => ("From now on, logging in to your Voyra account also needs a code from your authenticator app. Your other sessions have been signed out.",
                "Keep your recovery codes in a safe place. They are the way in if you lose your phone."),
            MfaChange.Disabled => ("Logging in to your Voyra account no longer needs a code from an authenticator app.",
                "You can turn two-factor authentication on again on the My account page."),
            MfaChange.AppReplaced => ("Only the new authenticator app works for your Voyra account now. Your other sessions have been signed out.",
                "Your recovery codes have not changed."),
            MfaChange.RecoveryCodesCreated => ("New recovery codes were created for your Voyra account. The old ones no longer work.",
                "Keep the new codes in a safe place."),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };

        return EmailLayout.Build(
            Subject(change),
            preview: intro,
            title: Subject(change),
            name,
            intro,
            note,
            footer: "If this was not you, reset your Voyra password now and check your two-factor settings.");
    }
}
