using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TwitterClone.Models;

namespace TwitterClone.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<User>(options)
{
    public DbSet<Tweet> Tweets => Set<Tweet>();
    public DbSet<Follow> Follows => Set<Follow>();
    public DbSet<TimelineEntry> TimelineEntries => Set<TimelineEntry>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<BackgroundJob> BackgroundJobs => Set<BackgroundJob>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<User>(entity =>
        {
            entity.Property(user => user.DisplayName).HasMaxLength(80);
            entity.Property(user => user.Bio).HasMaxLength(280);
        });

        builder.Entity<Tweet>(entity =>
        {
            entity.HasIndex(tweet => new { tweet.UserId, tweet.CreatedAt, tweet.Id });
            entity.Property(tweet => tweet.Content).HasMaxLength(280);
            entity.HasOne(tweet => tweet.User)
                .WithMany(user => user.Tweets)
                .HasForeignKey(tweet => tweet.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Follow>(entity =>
        {
            entity.HasKey(follow => new { follow.FollowerId, follow.FolloweeId });
            entity.HasIndex(follow => new { follow.FolloweeId, follow.CreatedAt });
            entity.HasOne(follow => follow.Follower)
                .WithMany()
                .HasForeignKey(follow => follow.FollowerId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(follow => follow.Followee)
                .WithMany()
                .HasForeignKey(follow => follow.FolloweeId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<TimelineEntry>(entity =>
        {
            entity.HasIndex(entry => new { entry.OwnerUserId, entry.CreatedAt, entry.Id });
            entity.HasIndex(entry => new { entry.TweetId, entry.OwnerUserId }).IsUnique();
            entity.HasOne(entry => entry.OwnerUser)
                .WithMany()
                .HasForeignKey(entry => entry.OwnerUserId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(entry => entry.ActorUser)
                .WithMany()
                .HasForeignKey(entry => entry.ActorUserId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(entry => entry.Tweet)
                .WithMany()
                .HasForeignKey(entry => entry.TweetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RefreshToken>(entity =>
        {
            entity.HasIndex(token => token.TokenHash).IsUnique();
            entity.HasIndex(token => new { token.UserId, token.CreatedAt });
            entity.Property(token => token.TokenHash).HasMaxLength(128);
            entity.Property(token => token.FamilyId).HasMaxLength(64);
            entity.Property(token => token.UserAgent).HasMaxLength(120);
            entity.Property(token => token.CreatedByIp).HasMaxLength(64);
            entity.HasOne(token => token.User)
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(token => token.ReplacedByToken)
                .WithMany()
                .HasForeignKey(token => token.ReplacedByTokenId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Notification>(entity =>
        {
            entity.HasIndex(notification => new { notification.UserId, notification.CreatedAt, notification.Id });
            entity.HasOne(notification => notification.User)
                .WithMany()
                .HasForeignKey(notification => notification.UserId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(notification => notification.ActorUser)
                .WithMany()
                .HasForeignKey(notification => notification.ActorUserId)
                .OnDelete(DeleteBehavior.NoAction);
            entity.HasOne(notification => notification.Tweet)
                .WithMany()
                .HasForeignKey(notification => notification.TweetId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<BackgroundJob>(entity =>
        {
            entity.HasIndex(job => new { job.Status, job.AvailableAt, job.Id });
            entity.Property(job => job.Type).HasConversion<string>();
            entity.Property(job => job.Status).HasConversion<string>();
        });
    }
}
