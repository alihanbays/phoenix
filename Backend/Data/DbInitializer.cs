using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Data.Common;
using TwitterClone.Infrastructure;
using TwitterClone.Models;

namespace TwitterClone.Data;

public static class DbInitializer
{
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await EnsureSchemaAsync(dbContext, logger, cancellationToken);
        await SeedAsync(scope.ServiceProvider, logger, cancellationToken);
    }

    private static async Task EnsureSchemaAsync(AppDbContext dbContext, ILogger logger, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                if (dbContext.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true
                    && await IsLegacySqliteSchemaAsync(dbContext, cancellationToken))
                {
                    await dbContext.Database.EnsureDeletedAsync(cancellationToken);
                }

                await dbContext.Database.EnsureCreatedAsync(cancellationToken);
                return;
            }
            catch (Exception exception) when (attempt < 5)
            {
                logger.LogWarning(exception, "Database bootstrap attempt {Attempt} failed. Retrying.", attempt);
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancellationToken);
            }
        }
    }

    private static async Task<bool> IsLegacySqliteSchemaAsync(AppDbContext dbContext, CancellationToken cancellationToken)
    {
        await using var connection = dbContext.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'BackgroundJobs';";
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull;
    }

    private static async Task SeedAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken)
    {
        var options = services.GetRequiredService<IOptions<SeedOptions>>().Value;
        if (!options.Enabled)
        {
            logger.LogInformation("Seed data disabled.");
            return;
        }

        var dbContext = services.GetRequiredService<AppDbContext>();
        if (await dbContext.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var userManager = services.GetRequiredService<UserManager<User>>();
        var demoUsers = new[]
        {
            new User { UserName = "ada", Email = "ada@example.com", DisplayName = "Ada Lovelace", Bio = "Distributed systems and graceful degradation.", CreatedAt = DateTime.UtcNow.AddDays(-120) },
            new User { UserName = "grace", Email = "grace@example.com", DisplayName = "Grace Hopper", Bio = "Shipping APIs, compilers, and strong operational habits.", CreatedAt = DateTime.UtcNow.AddDays(-110) },
            new User { UserName = "linus", Email = "linus@example.com", DisplayName = "Linus Torvalds", Bio = "Kernel-minded builder obsessed with throughput.", CreatedAt = DateTime.UtcNow.AddDays(-90) },
            new User { UserName = "margaret", Email = "margaret@example.com", DisplayName = "Margaret Hamilton", Bio = "Reliability-first engineering leader.", CreatedAt = DateTime.UtcNow.AddDays(-80) },
            new User { UserName = "ken", Email = "ken@example.com", DisplayName = "Ken Thompson", Bio = "Minimalism, performance, and sharp system boundaries.", CreatedAt = DateTime.UtcNow.AddDays(-70) }
        };

        foreach (var user in demoUsers)
        {
            var result = await userManager.CreateAsync(user, options.DemoPassword);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Failed to seed user {user.UserName}: {string.Join(", ", result.Errors.Select(error => error.Description))}");
            }
        }

        var usersByUsername = demoUsers.ToDictionary(user => user.UserName ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        dbContext.Follows.AddRange(
            new Follow { FollowerId = usersByUsername["ada"].Id, FolloweeId = usersByUsername["grace"].Id, CreatedAt = DateTime.UtcNow.AddDays(-30) },
            new Follow { FollowerId = usersByUsername["ada"].Id, FolloweeId = usersByUsername["linus"].Id, CreatedAt = DateTime.UtcNow.AddDays(-29) },
            new Follow { FollowerId = usersByUsername["grace"].Id, FolloweeId = usersByUsername["margaret"].Id, CreatedAt = DateTime.UtcNow.AddDays(-28) },
            new Follow { FollowerId = usersByUsername["grace"].Id, FolloweeId = usersByUsername["ken"].Id, CreatedAt = DateTime.UtcNow.AddDays(-27) },
            new Follow { FollowerId = usersByUsername["linus"].Id, FolloweeId = usersByUsername["ada"].Id, CreatedAt = DateTime.UtcNow.AddDays(-26) },
            new Follow { FollowerId = usersByUsername["margaret"].Id, FolloweeId = usersByUsername["ada"].Id, CreatedAt = DateTime.UtcNow.AddDays(-25) },
            new Follow { FollowerId = usersByUsername["ken"].Id, FolloweeId = usersByUsername["grace"].Id, CreatedAt = DateTime.UtcNow.AddDays(-24) });

        var seedTweets = BuildSeedTweets(usersByUsername);
        dbContext.Tweets.AddRange(seedTweets);
        await dbContext.SaveChangesAsync(cancellationToken);

        var follows = await dbContext.Follows.AsNoTracking().ToListAsync(cancellationToken);
        var timelineEntries = seedTweets
            .SelectMany(tweet =>
            {
                var ownerIds = follows
                    .Where(follow => follow.FolloweeId == tweet.UserId)
                    .Select(follow => follow.FollowerId)
                    .Append(tweet.UserId)
                    .Distinct(StringComparer.Ordinal);

                return ownerIds.Select(ownerId => new TimelineEntry
                {
                    OwnerUserId = ownerId,
                    ActorUserId = tweet.UserId,
                    TweetId = tweet.Id,
                    CreatedAt = tweet.CreatedAt
                });
            })
            .ToList();

        dbContext.TimelineEntries.AddRange(timelineEntries);
        dbContext.Notifications.AddRange(
            new Notification
            {
                UserId = usersByUsername["grace"].Id,
                ActorUserId = usersByUsername["ada"].Id,
                Type = "follow",
                Message = "Ada Lovelace followed you.",
                CreatedAt = DateTime.UtcNow.AddHours(-8)
            },
            new Notification
            {
                UserId = usersByUsername["ada"].Id,
                ActorUserId = usersByUsername["linus"].Id,
                Type = "follow",
                Message = "Linus Torvalds followed you.",
                CreatedAt = DateTime.UtcNow.AddHours(-6)
            });

        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded demo social graph with {UserCount} users and {TweetCount} tweets.", demoUsers.Length, seedTweets.Count);
    }

    private static List<Tweet> BuildSeedTweets(IReadOnlyDictionary<string, User> usersByUsername)
    {
        var start = DateTime.UtcNow.AddHours(-18);
        var entries = new List<(string Username, string Content)>
        {
            ("ada", "Fanout-on-write is trading higher write amplification for lower read latency on hot home feeds."),
            ("grace", "JWT access tokens stay short lived here, while refresh tokens rotate and are stored hashed for replay defense."),
            ("linus", "Once home feed reads dominate, the first bottleneck is usually timeline fanout and cache invalidation pressure, not HTML rendering."),
            ("margaret", "Operational readiness means rate limiting, health checks, structured logs, and honest tradeoff docs."),
            ("ken", "You can keep the UI light when the backend tells a stronger engineering story."),
            ("ada", "Redis is caching the hottest first-page reads; when it misses, we fall back to the relational store with cursor pagination."),
            ("grace", "Background jobs are persisted in the database so fanout survives restarts during local demos."),
            ("linus", "A benchmark path is only useful if it names the likely failure mode instead of hiding it."),
            ("margaret", "Follower backfills are asynchronous here, which keeps writes responsive but allows short-lived feed lag."),
            ("ken", "Good resume projects show what breaks first and how you would re-architect after that.")
        };

        return entries.Select((entry, index) => new Tweet
        {
            UserId = usersByUsername[entry.Username].Id,
            Content = entry.Content,
            CreatedAt = start.AddMinutes(index * 17)
        }).ToList();
    }
}
