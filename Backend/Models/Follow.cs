namespace TwitterClone.Models;

public sealed class Follow
{
    public string FollowerId { get; set; } = string.Empty;

    public User Follower { get; set; } = null!;

    public string FolloweeId { get; set; } = string.Empty;

    public User Followee { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
