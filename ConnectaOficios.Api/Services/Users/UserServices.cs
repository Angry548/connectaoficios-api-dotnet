using AutoMapper;
using ConnectaOficios.Api.DTOs.Common;
using ConnectaOficios.Api.DTOs.Users;
using ConnectaOficios.Api.Security;
using ConnectaOficios.Domain.Data;
using ConnectaOficios.Domain.Entities;
using ConnectaOficios.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using ConnectaOficios.Api.Services.Email;

namespace ConnectaOficios.Api.Services.Users;

public class UserServices : IUserServices
{
    private readonly ApplicationDbContext _db;
    private readonly IMapper _mapper;
    private readonly IJwtService _jwtService;
    private readonly IEmailService _emailService;
    private readonly IConfiguration? _configuration;

    public UserServices(
    ApplicationDbContext db,
    IMapper mapper,
    IJwtService jwtService,
    IHostEnvironment environment,
    IEmailService emailService,
    IConfiguration? configuration = null)
    {
        _db = db;
        _mapper = mapper;
        _jwtService = jwtService;
        _emailService = emailService;
        _configuration = configuration;
    }

    public async Task<UserResponse?> Register(UserRequest user)
    {
        if (user.RolId != 1 && user.RolId != 2)
        {
            return null;
        }

        if (!System.ComponentModel.DataAnnotations.Validator.TryValidateObject(user,
            new System.ComponentModel.DataAnnotations.ValidationContext(user),
            new List<System.ComponentModel.DataAnnotations.ValidationResult>(), true)) return null;

        var normalizedEmail = user.Correo.Trim();

        var emailExists = await _db.Usuarios
            .AnyAsync(u => u.Correo == normalizedEmail);

        if (emailExists)
        {
            return null;
        }

        var usuario = _mapper.Map<Usuario>(user);

        usuario.Nombre = user.Nombre.Trim();
        usuario.Correo = normalizedEmail;
        usuario.Telefono = user.Telefono?.Trim();

        usuario.PasswordHash = BCrypt.Net.BCrypt.HashPassword(
            user.Password
        );

        usuario.RolId = user.RolId;
        usuario.Estado = EstadoUsuario.Activo;
        usuario.FechaCreacion = DateTime.UtcNow;

        _db.Usuarios.Add(usuario);

        await _db.SaveChangesAsync();

        await _db.Entry(usuario)
            .Reference(u => u.Rol)
            .LoadAsync();

        return _mapper.Map<UserResponse>(usuario);
    }

    public async Task<LoginResponse?> Login(LoginRequest login)
    {
        var normalizedEmail = login.Correo.Trim();

        var usuario = await _db.Usuarios
            .Include(u => u.Rol)
            .FirstOrDefaultAsync(u =>
                u.Correo == normalizedEmail);

        if (usuario == null)
        {
            return null;
        }

        if (usuario.Estado != EstadoUsuario.Activo)
        {
            return null;
        }

        var passwordValid = BCrypt.Net.BCrypt.Verify(
            login.Password,
            usuario.PasswordHash
        );

        if (!passwordValid)
        {
            return null;
        }

        usuario.UltimoAcceso = DateTime.UtcNow;
        var refreshToken = CreateRefreshToken(usuario.Id);
        _db.RefreshTokens.Add(refreshToken.Entity);
        var token = _jwtService.GenerateToken(usuario);
        await _db.SaveChangesAsync();

        return new LoginResponse
        {
            Token = token,
            RefreshToken = refreshToken.Raw,
            Usuario = _mapper.Map<UserResponse>(usuario)
        };
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private (string Raw, RefreshToken Entity) CreateRefreshToken(int userId)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.UtcNow;
        var days = _configuration?.GetValue<int>("Jwt:RefreshTokenExpirationDays") ?? 30;
        if (days <= 0) days = 30;
        return (raw, new RefreshToken
        {
            UsuarioId = userId, TokenHash = HashToken(raw), FechaCreacion = now,
            FechaExpiracion = now.AddDays(days)
        });
    }

    public async Task<LoginResponse?> Refresh(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken) || refreshToken.Length > 256) return null;
        var hash = HashToken(refreshToken);
        var current = await _db.RefreshTokens.Include(x => x.Usuario).ThenInclude(x => x.Rol)
            .SingleOrDefaultAsync(x => x.TokenHash == hash);
        var now = DateTime.UtcNow;
        if (current == null || current.FechaRevocacion != null || current.FechaExpiracion <= now ||
            current.Usuario == null || current.Usuario.Estado != EstadoUsuario.Activo) return null;

        var next = CreateRefreshToken(current.UsuarioId);
        var accessToken = _jwtService.GenerateToken(current.Usuario);
        current.FechaRevocacion = now;
        current.ReemplazadoPorTokenHash = next.Entity.TokenHash;
        _db.RefreshTokens.Add(next.Entity);
        try
        {
            // SaveChanges is atomic on relational providers; the concurrency token permits only one winner.
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return null;
        }
        return new LoginResponse { Token = accessToken, RefreshToken = next.Raw,
            Usuario = _mapper.Map<UserResponse>(current.Usuario) };
    }

    public async Task Logout(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken) || refreshToken.Length > 256) return;
        var hash = HashToken(refreshToken);
        var token = await _db.RefreshTokens.SingleOrDefaultAsync(x => x.TokenHash == hash);
        if (token == null || token.FechaRevocacion != null) return;
        token.FechaRevocacion = DateTime.UtcNow;
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { /* Already consumed or revoked. */ }
    }

    private async Task RevokeUserTokens(int userId)
    {
        var now = DateTime.UtcNow;
        var tokens = await _db.RefreshTokens.Where(x => x.UsuarioId == userId &&
            x.FechaRevocacion == null && x.FechaExpiracion > now).ToListAsync();
        foreach (var token in tokens) token.FechaRevocacion = now;
    }

    public async Task<PagedResult<UserResponse>> GetAll(
    string? nombre = null,
    string? correo = null,
    int? rolId = null,
    int? estado = null,
    int page = 1,
    int pageSize = 10)
    {
        page = Math.Max(page, 1);

        pageSize = Math.Clamp(
            pageSize,
            1,
            100
        );

        var query = _db.Usuarios
            .AsNoTracking()
            .Include(u => u.Rol)
            .Where(u =>
                u.RolId == 1 ||
                u.RolId == 2
            )
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(nombre))
        {
            var nombreFiltro =
                nombre.Trim();

            query = query.Where(u =>
                EF.Functions.Like(
                    u.Nombre,
                    $"%{nombreFiltro}%"
                )
            );
        }

        if (!string.IsNullOrWhiteSpace(correo))
        {
            var correoFiltro =
                correo.Trim();

            query = query.Where(u =>
                EF.Functions.Like(
                    u.Correo,
                    $"%{correoFiltro}%"
                )
            );
        }

        if (rolId.HasValue)
        {
            query = query.Where(u =>
                u.RolId == rolId.Value
            );
        }

        if (estado.HasValue)
        {
            query = query.Where(u =>
                (int)u.Estado ==
                estado.Value
            );
        }

        var totalItems =
            await query.CountAsync();

        var usuarios = await query
            .OrderBy(u => u.Nombre)
            .ThenBy(u => u.Id)
            .Skip(
                (page - 1) *
                pageSize
            )
            .Take(pageSize)
            .ToListAsync();

        var items = _mapper
            .Map<IEnumerable<UserResponse>>(
                usuarios
            )
            .ToList();

        return new PagedResult<UserResponse>
        {
            Items = items,

            Page = page,

            PageSize = pageSize,

            TotalItems = totalItems,

            TotalPages =
                totalItems == 0
                    ? 0
                    : (int)Math.Ceiling(
                        totalItems /
                        (double)pageSize
                    )
        };
    }

    public async Task<IEnumerable<UserSearchResponse>> Search(
    string texto,
    int? rolId = null,
    int limit = 10)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return [];
        }

        var termino =
            texto.Trim();

        if (termino.Length < 2)
        {
            return [];
        }

        limit = Math.Clamp(
            limit,
            1,
            20
        );

        var query = _db.Usuarios
            .AsNoTracking()
            .Include(u => u.Rol)
            .Where(u =>
                (u.RolId == 1 ||
                 u.RolId == 2) &&
                u.Estado ==
                    EstadoUsuario.Activo
            )
            .AsQueryable();

        if (rolId.HasValue)
        {
            query = query.Where(u =>
                u.RolId ==
                rolId.Value
            );
        }

        query = query.Where(u =>
            EF.Functions.Like(
                u.Nombre,
                $"%{termino}%"
            ) ||
            EF.Functions.Like(
                u.Correo,
                $"%{termino}%"
            )
        );

        return await query
            .OrderBy(u => u.Nombre)
            .ThenBy(u => u.Id)
            .Take(limit)
            .Select(u =>
                new UserSearchResponse
                {
                    Id = u.Id,

                    Nombre =
                        u.Nombre,

                    Correo =
                        u.Correo,

                    RolId =
                        u.RolId,

                    Rol =
                        u.Rol.Nombre
                }
            )
            .ToListAsync();
    }

    public async Task<UserResponse?> GetById(int id)
    {
        var usuario = await _db.Usuarios
            .AsNoTracking()
            .Include(u => u.Rol)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (usuario == null)
        {
            return null;
        }

        return _mapper.Map<UserResponse>(usuario);
    }

    public async Task<UserResponse?> ChangeStatus(
        int id,
        int estado)
    {
        var usuario = await _db.Usuarios
            .Include(u => u.Rol)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (usuario == null)
        {
            return null;
        }

        if (usuario.RolId == 3 || usuario.RolId == 4)
        {
            return null;
        }

        if (estado != (int)EstadoUsuario.Activo &&
            estado != (int)EstadoUsuario.Inactivo)
        {
            return null;
        }

        usuario.Estado = (EstadoUsuario)estado;
        usuario.FechaActualizacion = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return _mapper.Map<UserResponse>(usuario);
    }

    public async Task<PasswordChangeResult> ChangePassword(
        int userId,
        ChangePasswordRequest request)
    {
        var usuario = await _db.Usuarios
            .FirstOrDefaultAsync(u => u.Id == userId);

        if (usuario == null)
        {
            return new PasswordChangeResult
            {
                Success = false,
                Error = "USER_NOT_FOUND"
            };
        }

        if (usuario.Estado != EstadoUsuario.Activo)
        {
            return new PasswordChangeResult
            {
                Success = false,
                Error = "USER_INACTIVE"
            };
        }

        var currentPasswordIsValid =
            BCrypt.Net.BCrypt.Verify(
                request.CurrentPassword,
                usuario.PasswordHash
            );

        if (!currentPasswordIsValid)
        {
            return new PasswordChangeResult
            {
                Success = false,
                Error = "INVALID_CURRENT_PASSWORD"
            };
        }

        var samePassword = BCrypt.Net.BCrypt.Verify(
            request.NewPassword,
            usuario.PasswordHash
        );

        if (samePassword)
        {
            return new PasswordChangeResult
            {
                Success = false,
                Error = "SAME_PASSWORD"
            };
        }

        usuario.PasswordHash = BCrypt.Net.BCrypt.HashPassword(
            request.NewPassword
        );

        usuario.PasswordResetTokenHash = null;
        usuario.PasswordResetTokenExpiresAt = null;

        usuario.FechaActualizacion = DateTime.UtcNow;
        await RevokeUserTokens(usuario.Id);

        await _db.SaveChangesAsync();

        return new PasswordChangeResult
        {
            Success = true
        };
    }

    public async Task<PasswordResetRequestResult> RequestPasswordReset(
    ForgotPasswordRequest request)
    {
        var normalizedEmail = request.Correo.Trim();

        var usuario = await _db.Usuarios
            .FirstOrDefaultAsync(u =>
                u.Correo == normalizedEmail);

        // No revelamos si el correo existe o si está inactivo.
        if (usuario == null ||
            usuario.Estado != EstadoUsuario.Activo)
        {
            return new PasswordResetRequestResult
            {
                Accepted = true
            };
        }

        // Generar token criptográficamente seguro.
        var tokenBytes = RandomNumberGenerator.GetBytes(32);

        var resetToken = Convert.ToBase64String(tokenBytes);

        // Guardamos únicamente SHA-256(token).
        var tokenHashBytes = SHA256.HashData(
            Encoding.UTF8.GetBytes(resetToken)
        );

        var tokenHash = Convert.ToHexString(
            tokenHashBytes
        );

        usuario.PasswordResetTokenHash = tokenHash;

        usuario.PasswordResetTokenExpiresAt =
            DateTime.UtcNow.AddMinutes(15);

        usuario.FechaActualizacion = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        // El token real solamente se entrega al correo del usuario.
        await _emailService.SendPasswordResetEmailAsync(
            usuario.Correo,
            usuario.Nombre,
            resetToken
        );

        return new PasswordResetRequestResult
        {
            Accepted = true
        };
    }

    public async Task<PasswordResetResult> ResetPassword(
        ResetPasswordRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
        {
            return new PasswordResetResult
            {
                Success = false,
                Error = "TOKEN_INVALID"
            };
        }

        var tokenHashBytes = SHA256.HashData(
            Encoding.UTF8.GetBytes(request.Token)
        );

        var tokenHash = Convert.ToHexString(
            tokenHashBytes
        );

        var usuario = await _db.Usuarios
            .FirstOrDefaultAsync(u =>
                u.PasswordResetTokenHash == tokenHash);

        if (usuario == null)
        {
            return new PasswordResetResult
            {
                Success = false,
                Error = "TOKEN_INVALID"
            };
        }

        if (usuario.Estado != EstadoUsuario.Activo)
        {
            return new PasswordResetResult
            {
                Success = false,
                Error = "USER_INACTIVE"
            };
        }

        if (usuario.PasswordResetTokenExpiresAt == null)
        {
            return new PasswordResetResult
            {
                Success = false,
                Error = "TOKEN_INVALID"
            };
        }

        if (usuario.PasswordResetTokenExpiresAt <= DateTime.UtcNow)
        {
            usuario.PasswordResetTokenHash = null;
            usuario.PasswordResetTokenExpiresAt = null;
            usuario.FechaActualizacion = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            return new PasswordResetResult
            {
                Success = false,
                Error = "TOKEN_EXPIRED"
            };
        }

        var samePassword = BCrypt.Net.BCrypt.Verify(
            request.NewPassword,
            usuario.PasswordHash
        );

        if (samePassword)
        {
            return new PasswordResetResult
            {
                Success = false,
                Error = "SAME_PASSWORD"
            };
        }

        usuario.PasswordHash = BCrypt.Net.BCrypt.HashPassword(
            request.NewPassword
        );

        usuario.PasswordResetTokenHash = null;
        usuario.PasswordResetTokenExpiresAt = null;

        usuario.FechaActualizacion = DateTime.UtcNow;
        await RevokeUserTokens(usuario.Id);

        await _db.SaveChangesAsync();

        return new PasswordResetResult
        {
            Success = true
        };
    }
    public async Task<UserUpdateResult> UpdateCurrentUser(
    int userId,
    UserUpdateRequest request)
    {
        var usuario = await _db.Usuarios
            .Include(u => u.Rol)
            .FirstOrDefaultAsync(u => u.Id == userId);

        if (usuario == null)
        {
            return new UserUpdateResult
            {
                Success = false,
                Error = "USER_NOT_FOUND"
            };
        }

        if (usuario.Estado != EstadoUsuario.Activo)
        {
            return new UserUpdateResult
            {
                Success = false,
                Error = "USER_INACTIVE"
            };
        }

        var hasChanges =
            request.Nombre != null ||
            request.Correo != null ||
            request.Telefono != null;

        if (!hasChanges)
        {
            return new UserUpdateResult
            {
                Success = false,
                Error = "NO_FIELDS"
            };
        }

        if (request.Nombre != null)
        {
            var nombre = request.Nombre.Trim();

            if (string.IsNullOrWhiteSpace(nombre))
            {
                return new UserUpdateResult
                {
                    Success = false,
                    Error = "INVALID_NAME"
                };
            }

            usuario.Nombre = nombre;
        }

        if (request.Correo != null)
        {
            var correo = request.Correo.Trim();

            if (string.IsNullOrWhiteSpace(correo))
            {
                return new UserUpdateResult
                {
                    Success = false,
                    Error = "INVALID_EMAIL"
                };
            }

            var correoEnUso = await _db.Usuarios
                .AnyAsync(u =>
                    u.Correo == correo &&
                    u.Id != userId);

            if (correoEnUso)
            {
                return new UserUpdateResult
                {
                    Success = false,
                    Error = "EMAIL_EXISTS"
                };
            }

            usuario.Correo = correo;
        }

        if (request.Telefono != null)
        {
            var telefono = request.Telefono.Trim();

            usuario.Telefono =
                string.IsNullOrWhiteSpace(telefono)
                    ? null
                    : telefono;
        }

        usuario.FechaActualizacion = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        return new UserUpdateResult
        {
            Success = true,
            User = _mapper.Map<UserResponse>(usuario)
        };
    }
}