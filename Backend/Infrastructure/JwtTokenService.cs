using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using TwitterClone.Data;
using TwitterClone.Models;

namespace TwitterClone.Infrastructure;

public interface IJwtTokenService
{
    Task<AuthResponse> CreateTokenPairAsync(User user, string? userAgent, string? ipAddress, CancellationToken cancellationToken = default);

    Task<AuthResponse?> RefreshAsync(string refreshToken, string? userAgent, string? ipAddress, CancellationToken cancellationToken = default);

    Task<bool> RevokeAsync(string userId, string refreshToken, CancellationToken cancellationToken = default);
}

public sealed class JwtTokenService(
    AppDbContext dbContext,
    IOptions<AuthOptions> authOptions,
    ILogger<JwtTokenService> logger) : IJwtTokenService
{
    private readonly AuthOptions _options = authOptions.Value;

    public async Task<AuthResponse> CreateTokenPairAsync(User user, string? userAgent, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var (refreshToken, rawRefreshToken) = BuildRefreshToken(user.Id, userAgent, ipAddress, familyId: null);
        dbContext.RefreshTokens.Add(refreshToken);

        user.LastSeenAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        return await BuildAuthResponseAsync(user, rawRefreshToken, cancellationToken);
    }

    public async Task<AuthResponse?> RefreshAsync(string refreshToken, string? userAgent, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var hashedToken = HashToken(refreshToken);
        var existingToken = await dbContext.RefreshTokens
            .Include(token => token.User)
            .SingleOrDefaultAsync(token => token.TokenHash == hashedToken, cancellationToken);

        if (existingToken is null)
        {
            return null;
        }

        if (existingToken.RevokedAt is not null || existingToken.ExpiresAt <= DateTime.UtcNow)
        {
            await RevokeFamilyAsync(existingToken.UserId, existingToken.FamilyId, cancellationToken);
            logger.LogWarning("Rejected refresh token reuse for user {UserId}. Entire token family was revoked.", existingToken.UserId);
            return null;
        }

        var (replacementToken, rawReplacementToken) = BuildRefreshToken(existingToken.UserId, userAgent, ipAddress, existingToken.FamilyId);
        existingToken.RevokedAt = DateTime.UtcNow;
        existingToken.ReplacedByTokenId = replacementToken.Id;
        existingToken.User.LastSeenAt = DateTime.UtcNow;

        dbContext.RefreshTokens.Add(replacementToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        return await BuildAuthResponseAsync(existingToken.User, rawReplacementToken, cancellationToken);
    }

    public async Task<bool> RevokeAsync(string userId, string refreshToken, CancellationToken cancellationToken = default)
    {
        var hashedToken = HashToken(refreshToken);
        var storedToken = await dbContext.RefreshTokens
            .SingleOrDefaultAsync(token => token.UserId == userId && token.TokenHash == hashedToken, cancellationToken);

        if (storedToken is null || storedToken.RevokedAt is not null)
        {
            return false;
        }

        storedToken.RevokedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<AuthResponse> BuildAuthResponseAsync(User user, string refreshToken, CancellationToken cancellationToken)
    {
        var accessTokenExpiresAt = DateTime.UtcNow.AddMinutes(_options.AccessTokenMinutes);
        var accessToken = BuildAccessToken(user, accessTokenExpiresAt);
        var userSummary = await BuildUserSummaryAsync(user, cancellationToken);

        return new AuthResponse(accessToken, accessTokenExpiresAt, refreshToken, userSummary);
    }

    private string BuildAccessToken(User user, DateTime expiresAt)
    {
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.JwtKey));
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.UniqueName, user.UserName ?? string.Empty),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Name, user.UserName ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private (RefreshToken Token, string RawToken) BuildRefreshToken(string userId, string? userAgent, string? ipAddress, string? familyId)
    {
        var rawToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(64));
        var refreshToken = new RefreshToken
        {
            UserId = userId,
            TokenHash = HashToken(rawToken),
            ExpiresAt = DateTime.UtcNow.AddDays(_options.RefreshTokenDays),
            FamilyId = familyId ?? Guid.NewGuid().ToString("N"),
            UserAgent = userAgent,
            CreatedByIp = ipAddress
        };

        return (refreshToken, rawToken);
    }

    private async Task<UserSummaryResponse> BuildUserSummaryAsync(User user, CancellationToken cancellationToken)
    {
        var username = user.UserName ?? string.Empty;
        var followers = await dbContext.Follows.CountAsync(follow => follow.FolloweeId == user.Id, cancellationToken);
        var following = await dbContext.Follows.CountAsync(follow => follow.FollowerId == user.Id, cancellationToken);
        var tweets = await dbContext.Tweets.CountAsync(tweet => tweet.UserId == user.Id, cancellationToken);

        return new UserSummaryResponse(
            username,
            string.IsNullOrWhiteSpace(user.DisplayName) ? username : user.DisplayName,
            user.Bio,
            user.CreatedAt,
            followers,
            following,
            tweets);
    }

    private async Task RevokeFamilyAsync(string userId, string familyId, CancellationToken cancellationToken)
    {
        await dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.FamilyId == familyId && token.RevokedAt == null)
            .ExecuteUpdateAsync(updates => updates.SetProperty(token => token.RevokedAt, _ => DateTime.UtcNow), cancellationToken);
    }

    private static string HashToken(string token)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash);
    }
}
