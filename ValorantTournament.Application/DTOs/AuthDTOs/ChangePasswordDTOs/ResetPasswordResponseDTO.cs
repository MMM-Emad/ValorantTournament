namespace ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs
{
    public class ResetPasswordResponseDTO
    {
        public string Message { get; set; }
        public bool IsAuthenticated { get; set; } = false;
    }
}
