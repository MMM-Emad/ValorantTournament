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
        public EmailDomainAttribute()
            : base("That email address does not look valid.")
        {
        }

        public override bool IsValid(object? value)
        {
            if (value is not string email || string.IsNullOrWhiteSpace(email))
                return false;
            if (!new EmailAddressAttribute().IsValid(email.Trim()))
                return false;
            return HasDomainDot(email.Trim());
        }

        public static bool HasDomainDot(string email)
        {
            var at = email.LastIndexOf('@');
            if (at < 0 || at == email.Length - 1) return false;
            var domain = email[(at + 1)..];
            var dot = domain.LastIndexOf('.');
            return dot > 0 && dot < domain.Length - 1;
        }
    }
}
