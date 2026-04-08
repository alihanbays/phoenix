namespace TwitterClone.Models;

public sealed class TimelineEntry
{
    public long Id { get; set; }

    public string OwnerUserId { get; set; } = string.Empty;

    public User OwnerUser { get; set; } = null!;

    public long TweetId { get; set; }

    public Tweet Tweet { get; set; } = null!;

    public string ActorUserId { get; set; } = string.Empty;

    public User ActorUser { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
