using System.Threading.Channels;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;

namespace ValorantTournament.Infrastructure.Services.EmailVerficationServices
{
    // Singleton bounded channel behind IEmailQueue. 256 jobs is far
    // past anything the rate limits and mail budgets let callers
    // enqueue on a healthy provider; reaching it means Brevo is
    // hanging (30 s timeout per send, one worker), and dropping with
    // a log line beats queueing codes that expire before they send.
    public sealed class EmailQueue : IEmailQueue
    {
        private readonly Channel<EmailJob> _channel =
            Channel.CreateBounded<EmailJob>(new BoundedChannelOptions(256)
            {
                SingleReader = true,
                SingleWriter = false,
            });

        public ChannelReader<EmailJob> Reader => _channel.Reader;

        public bool TryEnqueue(EmailJob job) => _channel.Writer.TryWrite(job);
    }
}
