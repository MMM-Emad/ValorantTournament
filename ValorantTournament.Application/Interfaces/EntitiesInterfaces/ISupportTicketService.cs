using ValorantTournament.Application.DTOs.TicketDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface ISupportTicketService
    {
        Task<MyTicketResponseDTO> GetMineAsync(string userId);
        Task<TicketResponseDTO> CreateAsync(string userId, CreateTicketForm form, CancellationToken cancellationToken = default);
        Task<TicketResponseDTO> ReplyAsync(int ticketId, string userId, bool isMainAdmin, ReplyTicketForm form, CancellationToken cancellationToken = default);
        Task<TicketResponseDTO> CloseAsync(int ticketId, string userId, bool isMainAdmin);
        Task<TicketListResponseDTO> ListForAdminAsync(string userId, bool isMainAdmin, int page, string? search);
        Task<TicketResponseDTO> GetForAdminAsync(int ticketId, string userId, bool isMainAdmin);
        Task<TicketCountDTO> OpenCountAsync(string userId, bool isMainAdmin);

        // Guest tickets: no account, a secret emailed link instead. The
        // token is the credential; a wrong one answers like a missing
        // ticket. Closing deletes the ticket completely.
        Task<TicketResponseDTO> CreateGuestAsync(CreateGuestTicketForm form, CancellationToken cancellationToken = default);
        Task<TicketResponseDTO> GetGuestAsync(string token);
        Task<TicketResponseDTO> ReplyGuestAsync(string token, ReplyTicketForm form, CancellationToken cancellationToken = default);
        Task<TicketResponseDTO> CloseGuestAsync(string token);
        Task<TicketResponseDTO> ResendGuestLinkAsync(ResendGuestLinkForm form, CancellationToken cancellationToken = default);

        // Retention purge, run by the hourly background service — never
        // inside a request, where deleting a batch of screenshots could
        // hold the response open.
        Task PurgeExpiredAsync(CancellationToken cancellationToken = default);
    }
}
