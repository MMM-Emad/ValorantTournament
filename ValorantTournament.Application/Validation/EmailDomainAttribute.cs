using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.Validation
{
    // [EmailAddress] alone accepts "player@gmail" — syntactically fine,
    // undeliverable in practice. An account (or guest ticket) created
    // with it can never receive its OTP or secret link and squats its
    // slot until retention purges it. Require a dot in the domain part
    // with something on both sides. Applied where an address is first
    // recorded, not where an existing one is looked up (login, forgot,
    // reset), so a legacy address can still sign in and recover.
    public sealed class EmailDomainAttribute : ValidationAttribute
    {
        // One shared instance: attributes are created per validation, and
        // EmailAddressAttribute carries no per-call state.
        private static readonly EmailAddressAttribute EmailAddress = new();

        public EmailDomainAttribute()
            : base("That email address does not look valid.")
        {
        }

        public override bool IsValid(object? value)
        {
            if (value is not string email || string.IsNullOrWhiteSpace(email))
                return false;
            var trimmed = email.Trim();
            if (!EmailAddress.IsValid(trimmed))
                return false;
            return HasDomainDot(trimmed);
        }

        // Also the dot rules EmailAddressAttribute skips: it accepts
        // "a..b@x.y", ".a@x.y", "a.@x.y", "a@.x.y" and "a@x..y", none of
        // which any mail provider will deliver to — the same stranded
        // account the domain dot exists to prevent.
        public static bool HasDomainDot(string email)
        {
            var at = email.LastIndexOf('@');
            if (at <= 0 || at == email.Length - 1) return false;
            var local = email[..at];
            var domain = email[(at + 1)..];
            if (local.Contains('@')
                || local.StartsWith('.') || local.EndsWith('.')
                || domain.StartsWith('.') || domain.EndsWith('.')
                || email.Contains(".."))
                return false;
            var dot = domain.LastIndexOf('.');
            return dot > 0 && dot < domain.Length - 1;
        }
    }
}
