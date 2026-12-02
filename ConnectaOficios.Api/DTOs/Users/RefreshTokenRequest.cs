using System.ComponentModel.DataAnnotations;

namespace ConnectaOficios.Api.DTOs.Users;

public class RefreshTokenRequest
{
    [Required]
    [StringLength(256, MinimumLength = 1)]
    public string RefreshToken { get; set; } = string.Empty;
}
