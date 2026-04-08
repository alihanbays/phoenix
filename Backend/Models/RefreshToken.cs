using System.ComponentModel.DataAnnotations;

namespace TwitterClone.Models;

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [MaxLength(128)]
    public string TokenHash { get; set; } = string.Empty;

    [MaxLength(64)]
    public string FamilyId { get; set; } = string.Empty;

    public string UserId { get; set; } = string.Empty;

    public User User { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime ExpiresAt { get; set; }

    public DateTime? RevokedAt { get; set; }

    public Guid? ReplacedByTokenId { get; set; }

    public RefreshToken? ReplacedByToken { get; set; }

    [MaxLength(120)]
    public string? UserAgent { get; set; }

    [MaxLength(64)]
    public string? CreatedByIp { get; set; }
}
