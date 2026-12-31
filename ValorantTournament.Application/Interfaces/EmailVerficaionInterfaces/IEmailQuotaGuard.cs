namespace ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces
{
    // Mail categories competing for one provider quota. Password reset
    // is the one a locked-out player cannot work around, so it holds
    // the large reserved share; the others are capped small enough
    // that flooding them cannot starve resets.
    public enum EmailQuotaCategory
    {
        PasswordReset,
        EmailChange,
        GuestTicket
    }

    // Daily provider-quota budget, reserved before a send and
    // refunded when the send fails, so a provider outage does not
    // spend quota no mail used. In-memory and per-process like the
    // other daily ceilings: a restart refills it, which only matters
    // under an active flood, and it is one more reason the API runs
    // as a single instance (see OPS.md).
    public interface IEmailQuotaGuard
    {
        bool TryReserve(EmailQuotaCategory category);
        void Refund(EmailQuotaCategory category);
    }
}
