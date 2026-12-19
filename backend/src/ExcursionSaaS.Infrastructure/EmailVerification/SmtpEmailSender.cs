using ExcursionSaaS.Application.Emails;
using ExcursionSaaS.Application.Interfaces.Communication;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;

namespace ExcursionSaaS.Infrastructure.EmailVerification
{
    public class SmtpEmailSender : IEmailSender
    {
        #region Constructor
        private const string LogoResource = "voyra-logo.jpg";

        private readonly IConfiguration _configuration;

        public SmtpEmailSender(IConfiguration configuration)
        {
            _configuration = configuration;
        }
        #endregion

        #region Email Delivery
        public async Task SendEmailAsync(string toEmail, string subject, string htmlBody)
        {
            var host = _configuration["Smtp:Host"]
                ?? throw new InvalidOperationException("Smtp host is not configured");
            var port = int.Parse(_configuration["Smtp:Port"]
                ?? throw new InvalidOperationException("Smtp port is not configured"));
            var username = _configuration["Smtp:Username"]
                ?? throw new InvalidOperationException("Smtp username in not configured");
            var password = _configuration["Smtp:Password"]
                ?? throw new InvalidOperationException("Smtp password in not configured");
            var from = _configuration["Smtp:From"] ?? username;
            var enableSsl = bool.Parse(_configuration["Smtp:EnableSsl"] ?? "true");

            using var client = new SmtpClient(host, port)
            {
                Credentials = new NetworkCredential(username, password),
                EnableSsl = enableSsl,
            };

            using var message = CreateMessage(from, toEmail, subject, htmlBody);
            await client.SendMailAsync(message);
        }

        /// <summary>
        /// Builds the message. The logo is attached to it, because email clients block embedded
        /// data URIs and a link would need a public address.
        /// </summary>
        public static MailMessage CreateMessage(string from, string toEmail, string subject, string htmlBody)
        {
            var html = AlternateView.CreateAlternateViewFromString(htmlBody, Encoding.UTF8, MediaTypeNames.Text.Html);

            if (htmlBody.Contains($"cid:{EmailLogo.ContentId}", StringComparison.Ordinal))
            {
                var image = typeof(SmtpEmailSender).Assembly.GetManifestResourceStream(LogoResource)
                    ?? throw new InvalidOperationException("The email logo is missing from the build.");
                html.LinkedResources.Add(new LinkedResource(image, MediaTypeNames.Image.Jpeg)
                {
                    ContentId = EmailLogo.ContentId,
                    ContentType = { Name = LogoResource },
                    TransferEncoding = TransferEncoding.Base64
                });
            }

            var message = new MailMessage { From = new MailAddress(from), Subject = subject };
            message.To.Add(toEmail);
            message.AlternateViews.Add(html);
            return message;
        }
        #endregion
    }
}
