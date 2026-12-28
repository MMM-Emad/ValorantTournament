namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    public static class EmailTemplates
    {
        public static (string Subject, string Html) PasswordResetOtp(string otp, int expiresInMinutes = 10) =>
            CodeEmail(
                subject: "Reset your password",
                heading: "Reset your password",
                intro: "We received a request to reset your password. Enter this code to choose a new one.",
                outro: "If you didn't ask for a password reset, you can ignore this email. Your password stays the same.",
                otp,
                expiresInMinutes);

        // Sent to the NEW address: reading the code back is the proof the player
        // owns the inbox they are moving the account to.
        public static (string Subject, string Html) EmailChangeOtp(string otp, int expiresInMinutes = 10) =>
            CodeEmail(
                subject: "Confirm your new email",
                heading: "Confirm your new email",
                intro: "Enter this code on your profile page to move your account to this email address.",
                outro: "If you didn't ask to change your email, you can ignore this message. Your account keeps its current address.",
                otp,
                expiresInMinutes);

        // Sent to the OLD address after a confirmed change: if the owner did not
        // make it, this is the message that tells them their account moved.
        public static (string Subject, string Html) EmailChangedNotice(string newEmail)
        {
            var safeNewEmail = System.Net.WebUtility.HtmlEncode(newEmail);
            var html = $$"""
            <!doctype html>
            <html>
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;padding:0;background:#0b131b;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#0b131b;padding:32px 12px;">
            <tr><td align="center">
            <table role="presentation" width="560" cellpadding="0" cellspacing="0" border="0" style="width:560px;max-width:560px;background:#16212b;border:1px solid #2a3641;border-radius:6px;">
            <tr><td style="height:4px;background:#ff4655;font-size:0;line-height:0;">&nbsp;</td></tr>
            <tr><td style="padding:28px 32px 0 32px;">
            <div style="font-family:Impact,'Arial Black',sans-serif;font-size:20px;letter-spacing:2px;color:#ece8e1;text-transform:uppercase;">Clutched</div>
            <div style="font-family:Arial,sans-serif;font-size:11px;letter-spacing:3px;color:#8494a0;text-transform:uppercase;margin-top:4px;">Tournaments</div>
            </td></tr>
            <tr><td style="padding:24px 32px 0 32px;">
            <h1 style="margin:0;font-family:Impact,'Arial Black',sans-serif;font-size:26px;letter-spacing:1px;color:#ece8e1;text-transform:uppercase;">Your email was changed</h1>
            <p style="margin:14px 0 0 0;font-family:Arial,sans-serif;font-size:15px;line-height:23px;color:#c7d0d8;">The email address on your Clutched account was just changed to {{safeNewEmail}}, and every other signed-in session was signed out.</p>
            </td></tr>
            <tr><td style="padding:22px 32px 28px 32px;">
            <div style="height:1px;background:#2a3641;font-size:0;line-height:0;">&nbsp;</div>
            <p style="margin:16px 0 0 0;font-family:Arial,sans-serif;font-size:12px;line-height:19px;color:#6f7d88;">If you made this change, nothing else is needed. If you did not, contact the tournament admins right away — somebody else may be in your account.</p>
            </td></tr>
            </table>
            <div style="font-family:Arial,sans-serif;font-size:11px;color:#4d5a64;margin-top:16px;">Clutched Tournaments</div>
            </td></tr></table>
            </body></html>
            """;
            return ("Your Clutched email was changed", html);
        }


        // Guest support: the link is the only way back into the ticket, so
        // it is in this email and nowhere else. Closing sends no email.
        public static (string Subject, string Html) GuestTicketOpened(string title, string link) =>
            LinkEmail(
                subject: "Your Clutched support ticket",
                heading: "Support ticket opened",
                intro: $"We received your ticket \"{System.Net.WebUtility.HtmlEncode(title)}\". " +
                    "Use your private link below to read replies and answer. " +
                    "Keep it to yourself: anyone with the link can open the ticket.",
                button: "Open my ticket",
                link,
                outro: "If you did not open this ticket, you can ignore this email.");

        // No ticket link here on purpose: only the hash is stored, so
        // the guest reuses the original link from the first email. The
        // button lands on /support?resend=1, which focuses the resend
        // form for anyone who lost that first email.
        public static (string Subject, string Html) GuestTicketAdminReplied(string title, string supportUrl) =>
            LinkEmail(
                subject: "An admin replied to your Clutched ticket",
                heading: "Admin replied",
                intro: $"An admin replied to your ticket \"{System.Net.WebUtility.HtmlEncode(title)}\". " +
                    "Open it with the private ticket link from our first email — " +
                    "that link still works. Lost that email? Use the button below " +
                    "to ask for a fresh link.",
                button: "Send me a fresh link",
                supportUrl,
                outro: "If you did not open this ticket, you can ignore this email.");

        private static (string Subject, string Html) LinkEmail(
            string subject, string heading, string intro, string button, string link, string outro)
        {
            var safeLink = System.Net.WebUtility.HtmlEncode(link);
            var html = $$"""
            <!doctype html>
            <html>
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;padding:0;background:#0b131b;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#0b131b;padding:32px 12px;">
            <tr><td align="center">
            <table role="presentation" width="560" cellpadding="0" cellspacing="0" border="0" style="width:560px;max-width:560px;background:#16212b;border:1px solid #2a3641;border-radius:6px;">
            <tr><td style="height:4px;background:#ff4655;font-size:0;line-height:0;">&nbsp;</td></tr>
            <tr><td style="padding:28px 32px 0 32px;">
            <div style="font-family:Impact,'Arial Black',sans-serif;font-size:20px;letter-spacing:2px;color:#ece8e1;text-transform:uppercase;">Clutched</div>
            <div style="font-family:Arial,sans-serif;font-size:11px;letter-spacing:3px;color:#8494a0;text-transform:uppercase;margin-top:4px;">Tournaments</div>
            </td></tr>
            <tr><td style="padding:24px 32px 0 32px;">
            <h1 style="margin:0;font-family:Impact,'Arial Black',sans-serif;font-size:26px;letter-spacing:1px;color:#ece8e1;text-transform:uppercase;">{{heading}}</h1>
            <p style="margin:14px 0 0 0;font-family:Arial,sans-serif;font-size:15px;line-height:23px;color:#c7d0d8;">{{intro}}</p>
            </td></tr>
            <tr><td style="padding:22px 32px 0 32px;">
            <a href="{{safeLink}}" style="display:inline-block;background:#ff4655;color:#ffffff;font-family:Arial,sans-serif;font-size:14px;font-weight:bold;letter-spacing:1px;text-transform:uppercase;text-decoration:none;padding:14px 28px;">{{button}}</a>
            </td></tr>
            <tr><td style="padding:22px 32px 28px 32px;">
            <div style="height:1px;background:#2a3641;font-size:0;line-height:0;">&nbsp;</div>
            <p style="margin:16px 0 0 0;font-family:Arial,sans-serif;font-size:12px;line-height:19px;color:#6f7d88;">{{outro}}</p>
            </td></tr>
            </table>
            <div style="font-family:Arial,sans-serif;font-size:11px;color:#4d5a64;margin-top:16px;">Clutched Tournaments</div>
            </td></tr></table>
            </body></html>
            """;
            return (subject, html);
        }

        private static (string Subject, string Html) CodeEmail(
            string subject, string heading, string intro, string outro, string otp, int expiresInMinutes)
        {

            var preheader = $"Your code is {otp}. It expires in {expiresInMinutes} minutes.";

            var html = $$"""
            <!doctype html>
            <html>
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head>
            <body style="margin:0;padding:0;background:#0b131b;">
            <div style="display:none;max-height:0;overflow:hidden;opacity:0;">{{preheader}}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#0b131b;padding:32px 12px;">
            <tr><td align="center">
            <table role="presentation" width="560" cellpadding="0" cellspacing="0" border="0" style="width:560px;max-width:560px;background:#16212b;border:1px solid #2a3641;border-radius:6px;">
            <tr><td style="height:4px;background:#ff4655;font-size:0;line-height:0;">&nbsp;</td></tr>
            <tr><td style="padding:28px 32px 0 32px;">
            <div style="font-family:Impact,'Arial Black',sans-serif;font-size:20px;letter-spacing:2px;color:#ece8e1;text-transform:uppercase;">Clutched</div>
            <div style="font-family:Arial,sans-serif;font-size:11px;letter-spacing:3px;color:#8494a0;text-transform:uppercase;margin-top:4px;">Tournaments</div>
            </td></tr>
            <tr><td style="padding:24px 32px 0 32px;">
            <h1 style="margin:0;font-family:Impact,'Arial Black',sans-serif;font-size:26px;letter-spacing:1px;color:#ece8e1;text-transform:uppercase;">{{heading}}</h1>
            <p style="margin:14px 0 0 0;font-family:Arial,sans-serif;font-size:15px;line-height:23px;color:#c7d0d8;">{{intro}}</p>
            </td></tr>
            <tr><td style="padding:22px 32px 0 32px;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background:#070d12;border:1px solid #2a3641;border-radius:4px;">
            <tr><td align="center" style="padding:22px 12px;font-family:'Courier New',monospace;font-size:34px;font-weight:bold;letter-spacing:10px;color:#ff4655;">{{otp}}</td></tr>
            </table>
            </td></tr>
            <tr><td style="padding:18px 32px 0 32px;font-family:Arial,sans-serif;font-size:13px;color:#8494a0;line-height:20px;">The code expires in {{expiresInMinutes}} minutes.</td></tr>
            <tr><td style="padding:22px 32px 28px 32px;">
            <div style="height:1px;background:#2a3641;font-size:0;line-height:0;">&nbsp;</div>
            <p style="margin:16px 0 0 0;font-family:Arial,sans-serif;font-size:12px;line-height:19px;color:#6f7d88;">{{outro}}</p>
            </td></tr>
            </table>
            <div style="font-family:Arial,sans-serif;font-size:11px;color:#4d5a64;margin-top:16px;">Clutched Tournaments</div>
            </td></tr></table>
            </body></html>
            """;

            return (subject, html);
        }
    }

}
