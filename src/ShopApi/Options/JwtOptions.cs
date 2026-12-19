using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ShopApi.Models;

namespace ShopApi.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Issuer { get; set; } = "ShopApi";
    public string Audience { get; set; } = "ShopApiClients";
    /// <summary>At least 32 characters. Set via env var Jwt__SecretKey in production.</summary>
    public string SecretKey { get; set; } = string.Empty;
    public int ExpiryMinutes { get; set; } = 60;
}

public sealed class SeedOptions
{
    public const string SectionName = "Admin";
    public string? Email { get; set; }
    public string? Password { get; set; }
    public string FullName { get; set; } = "Administrator";
}

public sealed class TokenService(IOptions<JwtOptions> options)
{
    public const string RoleClaim = "role";
    public const string SubjectClaim = "sub";

    public (string Token, DateTime ExpiresAtUtc) Create(User user)
    {
        var jwt = options.Value;
        var expires = DateTime.UtcNow.AddMinutes(jwt.ExpiryMinutes);
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim(SubjectClaim, user.Id.ToString()),
                new Claim("email", user.Email),
                new Claim(RoleClaim, user.Role.ToString())
            ]),
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(jwt.SecretKey)),
                SecurityAlgorithms.HmacSha256)
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}
