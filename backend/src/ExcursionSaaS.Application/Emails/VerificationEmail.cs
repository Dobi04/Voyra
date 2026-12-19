using System.Net;

namespace ExcursionSaaS.Application.Emails;

/// <summary>
/// The verification code email. Email clients ignore most modern CSS, so the layout
/// uses tables and inline styles, and loads nothing from external addresses.
/// </summary>
public static class VerificationEmail
{
    public const string Subject = "Your Voyra verification code";

    public static string BuildHtml(string name, string code, int validityMinutes, bool isResend = false)
    {
        var safeName = WebUtility.HtmlEncode(name);
        var safeCode = WebUtility.HtmlEncode(code);
        var title = isResend ? "Here is your new code" : "Confirm your email address";
        var intro = isResend
            ? "You asked for a new verification code. The previous one no longer works."
            : "Welcome to Voyra! Enter this code in the app to finish creating your account.";

        return $$"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="color-scheme" content="light">
              <meta name="supported-color-schemes" content="light">
              <title>{{Subject}}</title>
            </head>
            <body style="margin:0;padding:0;background-color:#FAF8F5;">
              <div style="display:none;max-height:0;overflow:hidden;opacity:0;">Your code is {{safeCode}}. It is valid for {{validityMinutes}} minutes.</div>
              <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#FAF8F5" style="background-color:#FAF8F5;">
                <tr>
                  <td align="center" style="padding:32px 16px;">
                    <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#FFFFFF" style="max-width:520px;background-color:#FFFFFF;border:1px solid #EDE7DF;border-radius:20px;border-collapse:separate;overflow:hidden;font-family:Inter,'Segoe UI',Helvetica,Arial,sans-serif;">
                      <tr>
                        <td bgcolor="#D95F0E" style="height:6px;font-size:0;line-height:0;background-color:#D95F0E;background-image:linear-gradient(90deg,#D95F0E,#F28C1E,#F2B03D);">&nbsp;</td>
                      </tr>
                      <tr>
                        <td align="center" style="padding:28px 32px 4px;">
                          <img src="cid:{{EmailLogo.ContentId}}" width="180" alt="Voyra" style="display:block;width:180px;height:auto;border:0;color:#BD4E0B;font-size:28px;font-weight:800;">
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:20px 32px 8px;color:#2B3036;">
                          <h1 style="margin:0 0 16px;font-size:22px;line-height:30px;font-weight:700;">{{title}}</h1>
                          <p style="margin:0 0 12px;font-size:16px;line-height:26px;color:#515B66;">Hello {{safeName}},</p>
                          <p style="margin:0;font-size:16px;line-height:26px;color:#515B66;">{{intro}}</p>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:20px 32px;">
                          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0">
                            <tr>
                              <td align="center" bgcolor="#FFF7ED" style="padding:22px 12px;background-color:#FFF7ED;border:1px solid #FED7AA;border-radius:16px;">
                                <strong style="font-family:Consolas,Menlo,'Courier New',monospace;font-size:36px;line-height:44px;letter-spacing:8px;color:#963D0C;-webkit-user-select:all;user-select:all;">{{safeCode}}</strong>
                              </td>
                            </tr>
                          </table>
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:0 32px 32px;font-size:14px;line-height:22px;color:#515B66;">
                          The code is valid for <span style="font-weight:700;color:#2B3036;">{{validityMinutes}} minutes</span>. Do not share it with anyone.
                        </td>
                      </tr>
                      <tr>
                        <td style="padding:20px 32px;border-top:1px solid #EDE7DF;font-size:13px;line-height:20px;color:#6B737C;">
                          If you did not create a Voyra account, you can ignore this email.
                        </td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }
}
