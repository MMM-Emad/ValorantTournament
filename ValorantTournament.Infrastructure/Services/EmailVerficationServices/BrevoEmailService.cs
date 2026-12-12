using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Infrastructure.Settings;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    public class BrevoEmailService : IEmailService
    {
        private const string Endpoint = "https://api.brevo.com/v3/smtp/email";

        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        private readonly BrevoSettings _settings;
        private readonly ILogger<BrevoEmailService> _logger;

        public BrevoEmailService(IOptions<BrevoSettings> settings, ILogger<BrevoEmailService> logger)
        {
            _settings = settings.Value;
            _logger = logger;
        }

        public async Task SendEmailAsync(string toEmail, string subject, string htmlBody)
        {
            var payload = new
            {
                sender = new { name = _settings.SenderName, email = _settings.SenderEmail },
                to = new[] { new { email = toEmail } },
                subject = subject,
                htmlContent = htmlBody
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
            request.Headers.Add("api-key", _settings.ApiKey);
            request.Headers.Add("accept", "application/json");
            request.Content = JsonContent.Create(payload);

            using var response = await HttpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync();
                _logger.LogError("Brevo send failed with {StatusCode} for {To}. Response: {Error}",
                    (int)response.StatusCode, toEmail, error);

                throw new InvalidOperationException(
                    $"Brevo send failed ({(int)response.StatusCode}): {error}");
            }
        }
    }
}
