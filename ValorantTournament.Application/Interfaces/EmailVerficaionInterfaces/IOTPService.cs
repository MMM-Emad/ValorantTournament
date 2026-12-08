namespace ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces
{
    public interface IOTPService
    {
        string GenerateAndStoreOtp(string email);
        bool ValidateOtp(string email, string providedOtp);
    }
}
