using ConnectaOficios.Api.DTOs.Users;
using ConnectaOficios.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace ConnectaOficios.Tests.Services;

public class RefreshSessionTests
{
    private static async Task<LoginResponse> Login(ServiceFixture f)
    {
        var user = await f.Add();
        return (await f.Users.Login(new LoginRequest { Correo = user.Correo, Password = "LocalOnly-123!" }))!;
    }

    [Fact]
    public async Task LoginAndRotation_StoreOnlyHash_RejectReuse()
    {
        using var f = new ServiceFixture();
        var login = await Login(f);
        Assert.NotEmpty(login.Token); Assert.NotEmpty(login.RefreshToken);
        var stored = await f.Db.RefreshTokens.SingleAsync();
        Assert.NotEqual(login.RefreshToken, stored.TokenHash);
        var next = await f.Users.Refresh(login.RefreshToken);
        Assert.NotNull(next); Assert.NotEmpty(next.Token); Assert.NotEqual(login.RefreshToken, next.RefreshToken);
        Assert.NotNull(stored.FechaRevocacion); Assert.NotNull(stored.ReemplazadoPorTokenHash);
        Assert.Null(await f.Users.Refresh(login.RefreshToken));
        Assert.NotNull(await f.Users.Refresh(next.RefreshToken));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("inactive")]
    public async Task InvalidSession_IsRejected(string condition)
    {
        using var f = new ServiceFixture(); var login = await Login(f);
        var token = await f.Db.RefreshTokens.Include(x => x.Usuario).SingleAsync();
        if (condition == "expired") token.FechaExpiracion = DateTime.UtcNow.AddSeconds(-1);
        if (condition == "revoked") token.FechaRevocacion = DateTime.UtcNow;
        if (condition == "inactive") token.Usuario.Estado = EstadoUsuario.Inactivo;
        await f.Db.SaveChangesAsync();
        Assert.Null(await f.Users.Refresh(login.RefreshToken));
    }

    [Fact]
    public async Task Logout_IsIdempotentAndRejectsRefresh()
    {
        using var f = new ServiceFixture(); var login = await Login(f);
        await f.Users.Logout(login.RefreshToken); await f.Users.Logout(login.RefreshToken);
        Assert.Null(await f.Users.Refresh(login.RefreshToken));
    }

    [Fact]
    public async Task PasswordChange_RevokesPreviousSessions()
    {
        using var f = new ServiceFixture(); var login = await Login(f);
        var result = await f.Users.ChangePassword(login.Usuario.Id, new ChangePasswordRequest
        { CurrentPassword = "LocalOnly-123!", NewPassword = "AnotherLocal-456!" });
        Assert.True(result.Success); Assert.Null(await f.Users.Refresh(login.RefreshToken));
    }
    [Fact]
    public async Task PasswordReset_RevokesPreviousSessions()
    {
        using var f = new ServiceFixture(); var login = await Login(f);
        string? resetToken = null;
        f.Email.Setup(x => x.SendPasswordResetEmailAsync(login.Usuario.Correo, It.IsAny<string>(), It.IsAny<string>()))
            .Callback<string, string, string>((_, _, token) => resetToken = token).Returns(Task.CompletedTask);
        await f.Users.RequestPasswordReset(new ForgotPasswordRequest { Correo = login.Usuario.Correo });
        var result = await f.Users.ResetPassword(new ResetPasswordRequest { Token = resetToken!, NewPassword = "AnotherLocal-456!" });
        Assert.True(result.Success); Assert.Null(await f.Users.Refresh(login.RefreshToken));
    }
}
