namespace ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces
{
    public interface IOTPService
    {
        string GenerateAndStoreOtp(string email);

        // Same, but refused when this address was sent a code in the last
        // minute or five in the last hour. The existing code stays valid, so
        // a refused resend cannot burn the code the player is typing, and the
        // mail quota cannot be drained through one inbox.
        bool TryGenerateAndStoreOtp(string email, out string otpCode);

        // The send failed after the code was stored: drop the code and the
        // cooldown so the player can retry, keeping the hourly count.
        void ReleaseOtp(string email);

        bool ValidateOtp(string email, string providedOtp);
    }
}
