using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    // Drains the email queue one job at a time, in enqueue order.
    // Each job resolves its sender from a fresh scope, the same
    // lifetime the old per-send Task.Run scopes gave it. A failed
    // send is logged and dropped, never retried: every caller has a
    // user-driven way back (ask for a new code, resend the link),
    // and a retry loop here would spend provider quota re-mailing
    // addresses that just refused. Queued jobs do not survive a
    // restart, exactly as the fire-and-forget sends did not.
    public sealed class EmailBackgroundService : BackgroundService
    {
        private readonly EmailQueue _queue;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IEmailQuotaGuard _quota;
        private readonly ILogger<EmailBackgroundService> _logger;

        public EmailBackgroundService(EmailQueue queue,
            IServiceScopeFactory scopeFactory,
            ILogger<EmailBackgroundService> logger,
            IEmailQuotaGuard? quota = null)
        {
            _queue = queue;
            _scopeFactory = scopeFactory;
            _logger = logger;
            _quota = quota ?? new EmailQuotaGuard();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var emailService = scope.ServiceProvider
                            .GetRequiredService<IEmailService>();
                        switch (job)
                        {
                            case SendEmailJob send:
                                try
                                {
                                    await emailService.SendEmailAsync(
                                        send.ToEmail, send.Subject, send.HtmlBody,
                                        stoppingToken);
                                }
                                catch
                                {
                                    // Refund the caller's reservation:
                                    // a failed send spent no provider
                                    // quota.
                                    send.OnFailure?.Invoke();
                                    throw;
                                }
                                break;
                            case PasswordResetOtpJob reset:
                                var otpService = scope.ServiceProvider
                                    .GetRequiredService<IOTPService>();
                                await SendPasswordResetOtpAsync(
                                    reset.Email, otpService, emailService,
                                    stoppingToken);
                                break;
                        }
                    }
                    catch (OperationCanceledException)
                        when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        // One bad send must not stop the drain: the
                        // jobs behind it are other players' codes.
                        _logger.LogError(ex, "Background email send failed ({Job}).",
                            job.GetType().Name);
                    }
                    finally
                    {
                        // Clears the password-reset dedup mark (see
                        // EmailQueue) however the job ended, so a
                        // failed or cancelled send never leaves the
                        // address unable to ask for a new code.
                        _queue.MarkCompleted(job);
                    }
                }
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                // Normal shutdown; whatever is still queued is dropped.
            }
        }

        private async Task SendPasswordResetOtpAsync(
            string email, IOTPService otpService, IEmailService emailService,
            CancellationToken cancellationToken)
        {
            // Reserved at send time, before the code exists: the
            // reset share is the large one, but it is still a share,
            // and a flood of reset requests must not spend the
            // whole provider day either. No reservation, no code,
            // same vague answer the caller already gave.
            if (!_quota.TryReserve(EmailQuotaCategory.PasswordReset))
            {
                _logger.LogWarning(
                    "Password-reset mail quota spent for today; code skipped.");
                return;
            }

            // On cooldown or over the hourly budget nothing is sent and the
            // caller still answers with the same vague success: the code
            // already in the inbox stays valid, and the response must not
            // reveal whether the address exists or was mailed recently.
            if (!otpService.TryGenerateAndStoreOtp(email, out var otp))
            {
                _quota.Refund(EmailQuotaCategory.PasswordReset);
                return;
            }

            var (subject, htmlBody) = EmailTemplates.PasswordResetOtp(otp);
            try
            {
                await emailService.SendEmailAsync(
                    email, subject, htmlBody, cancellationToken);
            }
            catch
            {
                otpService.ReleaseOtp(email, otp);
                _quota.Refund(EmailQuotaCategory.PasswordReset);
                throw;
            }
        }
    }
}
