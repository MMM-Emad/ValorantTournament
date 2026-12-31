using Microsoft.Extensions.Configuration;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    // Strict-priority daily budget over the shared Brevo quota
    // (300/day free). Defaults: 285 total, of which password reset
    // may use 210, email change 35, guest tickets 35 — an attacker
    // registering throwaway accounts and rotating email-change or
    // guest mail hits their small caps and resets keep working.
    // All four numbers are configuration (EmailQuota:*) so a paid
    // plan raises them together; the guest cap also honours the
    // older SupportTickets:MaxGuestEmailsPerDay key. Category caps
    // are clamped to the daily total so a typo cannot promise more
    // mail than the provider allows.
    public sealed class EmailQuotaGuard : IEmailQuotaGuard
    {
        private readonly int _dailyLimit;
        private readonly Dictionary<EmailQuotaCategory, int> _caps;
        private readonly Dictionary<EmailQuotaCategory, int> _used = new();
        private readonly object _gate = new();
        private DateTime _dayUtc;

        public EmailQuotaGuard(IConfiguration? configuration = null)
        {
            _dailyLimit = ConfigInt(configuration, "EmailQuota:DailyLimit", 285);
            _caps = new Dictionary<EmailQuotaCategory, int>
            {
                [EmailQuotaCategory.PasswordReset] = Math.Min(_dailyLimit,
                    ConfigInt(configuration, "EmailQuota:PasswordResetLimit", 210)),
                [EmailQuotaCategory.EmailChange] = Math.Min(_dailyLimit,
                    ConfigInt(configuration, "EmailQuota:EmailChangeLimit", 35)),
                [EmailQuotaCategory.GuestTicket] = Math.Min(_dailyLimit,
                    ConfigInt(configuration, "EmailQuota:GuestTicketLimit",
                        ConfigInt(configuration,
                            "SupportTickets:MaxGuestEmailsPerDay", 35))),
            };
        }

        private static int ConfigInt(
            IConfiguration? configuration, string key, int fallback) =>
            configuration is not null
            && int.TryParse(configuration[key], out var value)
                ? Math.Clamp(value, 0, 1_000_000)
                : fallback;

        public bool TryReserve(EmailQuotaCategory category)
        {
            lock (_gate)
            {
                RollDayLocked();
                if (_used.Values.Sum() >= _dailyLimit)
                    return false;
                var used = _used.GetValueOrDefault(category);
                if (used >= _caps[category])
                    return false;
                _used[category] = used + 1;
                return true;
            }
        }

        public void Refund(EmailQuotaCategory category)
        {
            lock (_gate)
            {
                // A reservation from yesterday must not refund into
                // today's budget.
                if (_dayUtc != DateTime.UtcNow.Date)
                    return;
                if (_used.TryGetValue(category, out var used) && used > 0)
                    _used[category] = used - 1;
            }
        }

        private void RollDayLocked()
        {
            var today = DateTime.UtcNow.Date;
            if (_dayUtc == today)
                return;
            _dayUtc = today;
            _used.Clear();
        }
    }
}
