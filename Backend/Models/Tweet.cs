using System.ComponentModel.DataAnnotations;

namespace TwitterClone.Models;

public sealed class Tweet
{
    public long Id { get; set; }

    [Required]
    [MaxLength(280)]
    public string Content { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    public string UserId { get; set; } = string.Empty;

    public User User { get; set; } = null!;
}
