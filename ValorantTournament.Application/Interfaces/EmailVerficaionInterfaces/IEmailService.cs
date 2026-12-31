namespace ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces
{
    public interface IEmailService
    {
        // The token is the caller's request-abort signal: a caller who has
        // already disconnected should not hold a provider call open.
        // Callers whose mail must go out regardless (the email-change
        // notice to the old address, background sends) pass none.
        Task SendEmailAsync(string toEmail, string subject, string htmlBody,
            CancellationToken cancellationToken = default);
    }
}
