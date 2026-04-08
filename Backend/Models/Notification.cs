using System.ComponentModel.DataAnnotations;

namespace TwitterClone.Models;

public sealed class Notification
{
    public long Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public User User { get; set; } = null!;

    public string ActorUserId { get; set; } = string.Empty;

    public User ActorUser { get; set; } = null!;

    public long? TweetId { get; set; }

    public Tweet? Tweet { get; set; }

    [MaxLength(32)]
    public string Type { get; set; } = string.Empty;

    [MaxLength(280)]
    public string Message { get; set; } = string.Empty;

    public bool IsRead { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
