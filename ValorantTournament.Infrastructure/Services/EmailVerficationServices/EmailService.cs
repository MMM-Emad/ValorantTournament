using Microsoft.Extensions.Options;
using Resend;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Infrastructure.Settings;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    public class EmailService : IEmailService
    {
        private readonly ResendSettings _resendSettings;

        public EmailService(IOptions<ResendSettings> resendSettings)
        {
            _resendSettings = resendSettings.Value;
        }

        public async Task SendEmailAsync(string toEmail, string subject, string htmlBody)
        {
            IResend resend = ResendClient.Create(_resendSettings.ApiKey);

            var resp = await resend.EmailSendAsync(new EmailMessage()
            {
                From = "Sherlock <Sherlock@elattal.social>",
                To = toEmail,
                Subject = subject,
                HtmlBody = htmlBody,
            });
        }
    }
}
