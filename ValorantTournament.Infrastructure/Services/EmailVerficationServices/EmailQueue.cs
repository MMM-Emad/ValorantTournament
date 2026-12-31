using System.Collections.Concurrent;
using System.Threading.Channels;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    // Singleton bounded channel behind IEmailQueue. 256 jobs is far
    // past anything the rate limits and mail budgets let callers
    // enqueue on a healthy provider; reaching it means Brevo is
    // hanging (10 s timeout per send, one worker), and dropping with
    // a log line beats queueing codes that expire before they send.
    //
    // Password-reset jobs are deduplicated per address while one is
    // queued or sending: the OTP cooldown is only checked by the
    // worker at send time, so without this, repeated forgot-password
    // requests for one address -- 30 a minute per IP, more from many
    // addresses -- could fill all 256 slots with duplicates that
    // each no-op on the cooldown, dropping everyone else's mail
    // behind them while the provider is slow. A duplicate is
    // reported as enqueued: a code for that address is already on
    // its way, and the caller must not log it as a drop. The
    // pending mark is cleared by the worker once the job has been
    // processed (MarkCompleted), so a later request can queue a
    // fresh code; the 60 s resend cooldown outlasts a send, so
    // nothing is lost by refusing duplicates in between.
    public sealed class EmailQueue : IEmailQueue
    {
        private readonly Channel<EmailJob> _channel =
            Channel.CreateBounded<EmailJob>(new BoundedChannelOptions(256)
            {
                SingleReader = true,
                SingleWriter = false,
            });

        private readonly ConcurrentDictionary<string, byte> _pendingResets = new();

        public ChannelReader<EmailJob> Reader => _channel.Reader;

        public bool TryEnqueue(EmailJob job)
        {
            if (job is not PasswordResetOtpJob reset)
                return _channel.Writer.TryWrite(job);

            var key = Normalize(reset.Email);
            if (!_pendingResets.TryAdd(key, 0))
                return true;

            if (_channel.Writer.TryWrite(job))
                return true;

            // Queue full: the job never landed, so the address must
            // not stay marked pending with nothing coming.
            _pendingResets.TryRemove(key, out _);
            return false;
        }

        // Called by the worker after a job has been processed,
        // successfully or not, so a failed send does not block the
        // address from asking again.
        public void MarkCompleted(EmailJob job)
        {
            if (job is PasswordResetOtpJob reset)
                _pendingResets.TryRemove(Normalize(reset.Email), out _);
        }

        private static string Normalize(string email) =>
            email.Trim().ToLowerInvariant();
    }
}
