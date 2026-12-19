using Microsoft.EntityFrameworkCore;
using ShopApi.Data;
using ShopApi.DTOs;
using ShopApi.Exceptions;
using ShopApi.Models;
using ShopApi.Options;

namespace ShopApi.Services;

public sealed class AuthService(AppDbContext db, TokenService tokens)
{
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw new ConflictException("A user with this email already exists.");

        // Self-registration always creates a regular user; admins are promoted by other admins or seeded.
        var user = new User
        {
            Email = email,
            FullName = request.FullName.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            Role = UserRole.User
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return BuildResponse(user);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            throw new UnauthorizedException("Invalid email or password.");
        return BuildResponse(user);
    }

    private AuthResponse BuildResponse(User user)
    {
        var (token, expires) = tokens.Create(user);
        return new AuthResponse(token, expires, UserService.ToResponse(user));
    }
}

public sealed class UserService(AppDbContext db)
{
    public static UserResponse ToResponse(User u) => new(u.Id, u.Email, u.FullName, u.Role, u.CreatedAtUtc);

    public async Task<UserResponse> GetAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw new NotFoundException($"User {id} was not found.");
        return ToResponse(user);
    }

    public async Task<PagedResponse<UserResponse>> ListAsync(UserListQuery q, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().AsQueryable();
        if (q.Role.HasValue) query = query.Where(u => u.Role == q.Role);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            query = query.Where(u => u.Email.ToLower().Contains(s) || u.FullName.ToLower().Contains(s));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(u => u.CreatedAtUtc).ThenBy(u => u.Id)
            .Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToListAsync(ct);
        return new PagedResponse<UserResponse>(items.Select(ToResponse).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<UserResponse> UpdateRoleAsync(Guid id, UserRole role, Guid actingUserId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw new NotFoundException($"User {id} was not found.");
        if (id == actingUserId && role != UserRole.Admin)
            throw new BadRequestException("You cannot remove your own admin role.");
        user.Role = role;
        await db.SaveChangesAsync(ct);
        return ToResponse(user);
    }
}
