namespace ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces
{
    public interface IEmailService
    {
        Task SendEmailAsync(string toEmail, string subject, string htmlBody);
    }
}
