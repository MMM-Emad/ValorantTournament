namespace ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces
{
    public interface IOTPService
    {
        // Refused when this address was sent a code in the last
        // minute or five in the last hour. The existing code stays valid, so
        // a refused resend cannot burn the code the player is typing, and the
        // mail quota cannot be drained through one inbox.
        bool TryGenerateAndStoreOtp(string email, out string otpCode);

        // The send failed after the code was stored: drop the code and
        // refund its send-budget stamp, so a provider outage cannot spend
        // the player's five hourly sends on codes that never arrived.
        // The code identifies which send failed: a slow failure must not
        // release a newer code that replaced it meanwhile.
        void ReleaseOtp(string email, string otpCode);

        bool ValidateOtp(string email, string providedOtp);
    }
}
