using ValorantTournament.Application.DTOs.TicketDTOs;

namespace ValorantTournament.Application.Interfaces.EntitiesInterfaces
{
    public interface ISupportTicketService
    {
        Task<MyTicketResponseDTO> GetMineAsync(string userId);
        Task<TicketResponseDTO> CreateAsync(string userId, CreateTicketForm form);
        Task<TicketResponseDTO> ReplyAsync(int ticketId, string userId, bool isMainAdmin, ReplyTicketForm form);
        Task<TicketResponseDTO> CloseAsync(int ticketId, string userId, bool isMainAdmin);
        Task<TicketListResponseDTO> ListForAdminAsync(string userId, bool isMainAdmin, int page, string? search);
        Task<TicketResponseDTO> GetForAdminAsync(int ticketId, string userId, bool isMainAdmin);
        Task<TicketCountDTO> OpenCountAsync(string userId, bool isMainAdmin);
    }
}
