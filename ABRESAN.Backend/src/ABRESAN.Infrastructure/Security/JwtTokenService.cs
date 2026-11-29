using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ABRESAN.Application.Common.Interfaces;
using ABRESAN.Application.Common.Options;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace ABRESAN.Infrastructure.Security;

public sealed class JwtTokenService : ITokenService
{
    public const string PermissionClaimType = "perm";
    public const string SecurityStampClaimType = "sec_stamp";

    private readonly JwtOptions _options;
    private readonly IDateTimeProvider _clock;

    public JwtTokenService(IOptions<JwtOptions> options, IDateTimeProvider clock)
    {
        _options = options.Value;
        _clock = clock;
    }

    public IssuedTokenPair IssueTokenPair(
        User user,
        IReadOnlyCollection<string> roleCodes,
        IReadOnlyCollection<string> permissionCodes,
        string? existingFamilyId = null)
    {
        var now = _clock.UtcNow;
        var accessExpires = now.AddMinutes(_options.AccessTokenMinutes);
        var refreshExpires = now.AddDays(_options.RefreshTokenDays);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, user.Username),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(SecurityStampClaimType, user.SecurityStamp)
        };

        foreach (var role in roleCodes)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        foreach (var perm in permissionCodes)
        {
            claims.Add(new Claim(PermissionClaimType, perm));
        }

        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var descriptor = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: accessExpires.UtcDateTime,
            signingCredentials: credentials);

        var accessToken = new JwtSecurityTokenHandler().WriteToken(descriptor);

        var refreshBytes = RandomNumberGenerator.GetBytes(64);
        var refreshPlaintext = Convert.ToBase64String(refreshBytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var refreshHash = ComputeSha256Hash(refreshPlaintext);
        var familyId = string.IsNullOrWhiteSpace(existingFamilyId)
            ? Guid.NewGuid().ToString("N")
            : existingFamilyId;

        return new IssuedTokenPair(
            accessToken,
            accessExpires,
            refreshPlaintext,
            refreshHash,
            refreshExpires,
            familyId);
    }

    public string ComputeSha256Hash(string rawValue)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawValue));
        return Convert.ToHexString(bytes);
    }

    public string GenerateSecureCode(int byteLength = 24)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
