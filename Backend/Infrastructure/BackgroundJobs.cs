using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text.Json;
using TwitterClone.Data;
using TwitterClone.Models;

namespace TwitterClone.Infrastructure;

public interface IBackgroundJobDispatcher
{
    Task<long> EnqueueAsync<TPayload>(BackgroundJobType jobType, TPayload payload, DateTime? availableAt = null, CancellationToken cancellationToken = default);
}

public sealed class BackgroundJobDispatcher(AppDbContext dbContext) : IBackgroundJobDispatcher
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<long> EnqueueAsync<TPayload>(BackgroundJobType jobType, TPayload payload, DateTime? availableAt = null, CancellationToken cancellationToken = default)
    {
        var job = new BackgroundJob
        {
            Type = jobType,
            PayloadJson = JsonSerializer.Serialize(payload, SerializerOptions),
            AvailableAt = availableAt ?? DateTime.UtcNow
        };

        dbContext.BackgroundJobs.Add(job);
        await dbContext.SaveChangesAsync(cancellationToken);
        return job.Id;
    }
}

public sealed class BackgroundJobProcessor(
    IServiceScopeFactory serviceScopeFactory,
    IOptions<JobOptions> options,
    ILogger<BackgroundJobProcessor> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly JobOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pause = TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessOneAsync(stoppingToken);
                if (!processed)
                {
                    await Task.Delay(pause, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Background job processor loop failed.");
                await Task.Delay(pause, stoppingToken);
            }
        }
    }

    private async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        using var scope = serviceScopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var feedService = scope.ServiceProvider.GetRequiredService<IFeedService>();

        var candidateId = await dbContext.BackgroundJobs
            .Where(job => job.Status == BackgroundJobStatus.Pending && job.AvailableAt <= DateTime.UtcNow)
            .OrderBy(job => job.AvailableAt)
            .ThenBy(job => job.Id)
            .Select(job => job.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (candidateId == 0)
        {
            return false;
        }

        var claimed = await dbContext.BackgroundJobs
            .Where(job => job.Id == candidateId && job.Status == BackgroundJobStatus.Pending)
            .ExecuteUpdateAsync(
                updates => updates
                    .SetProperty(job => job.Status, BackgroundJobStatus.Processing)
                    .SetProperty(job => job.Attempts, job => job.Attempts + 1),
                cancellationToken);

        if (claimed == 0)
        {
            return true;
        }

        var job = await dbContext.BackgroundJobs.SingleAsync(existingJob => existingJob.Id == candidateId, cancellationToken);

        try
        {
            switch (job.Type)
            {
                case BackgroundJobType.TimelineFanout:
                    var fanoutPayload = JsonSerializer.Deserialize<TimelineFanoutJobPayload>(job.PayloadJson, SerializerOptions)
                        ?? throw new InvalidOperationException("Failed to deserialize timeline fanout payload.");
                    await HandleTimelineFanoutAsync(dbContext, feedService, fanoutPayload, cancellationToken);
                    break;

                case BackgroundJobType.TimelineBackfill:
                    var backfillPayload = JsonSerializer.Deserialize<TimelineBackfillJobPayload>(job.PayloadJson, SerializerOptions)
                        ?? throw new InvalidOperationException("Failed to deserialize timeline backfill payload.");
                    await HandleTimelineBackfillAsync(dbContext, feedService, backfillPayload, cancellationToken);
                    break;

                default:
                    throw new InvalidOperationException($"Unsupported background job type {job.Type}.");
            }

            job.Status = BackgroundJobStatus.Completed;
            job.ProcessedAt = DateTime.UtcNow;
            job.LastError = null;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Background job {JobId} of type {JobType} failed on attempt {Attempt}.", job.Id, job.Type, job.Attempts);

            job.Status = job.Attempts >= _options.MaxAttempts
                ? BackgroundJobStatus.Failed
                : BackgroundJobStatus.Pending;
            job.LastError = exception.Message;
            job.AvailableAt = DateTime.UtcNow.AddSeconds(Math.Min(60, Math.Pow(2, job.Attempts)));
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    private async Task HandleTimelineFanoutAsync(AppDbContext dbContext, IFeedService feedService, TimelineFanoutJobPayload payload, CancellationToken cancellationToken)
    {
        var tweet = await dbContext.Tweets.AsNoTracking()
            .SingleOrDefaultAsync(existingTweet => existingTweet.Id == payload.TweetId, cancellationToken)
            ?? throw new InvalidOperationException($"Tweet {payload.TweetId} was not found for fanout.");

        var followerIds = await dbContext.Follows
            .Where(follow => follow.FolloweeId == payload.AuthorUserId)
            .Select(follow => follow.FollowerId)
            .ToListAsync(cancellationToken);

        var ownerIds = followerIds
            .Append(payload.AuthorUserId)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        foreach (var ownerBatch in ownerIds.Chunk(Math.Max(25, _options.FanoutBatchSize)))
        {
            var batch = ownerBatch.ToArray();
            var existingOwnerIds = await dbContext.TimelineEntries
                .Where(entry => entry.TweetId == payload.TweetId && batch.Contains(entry.OwnerUserId))
                .Select(entry => entry.OwnerUserId)
                .ToListAsync(cancellationToken);

            var newEntries = batch
                .Except(existingOwnerIds, StringComparer.Ordinal)
                .Select(ownerId => new TimelineEntry
                {
                    OwnerUserId = ownerId,
                    ActorUserId = payload.AuthorUserId,
                    TweetId = payload.TweetId,
                    CreatedAt = tweet.CreatedAt
                })
                .ToList();

            if (newEntries.Count == 0)
            {
                continue;
            }

            dbContext.TimelineEntries.AddRange(newEntries);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await feedService.InvalidateHomeFeedsAsync(ownerIds, cancellationToken);
    }

    private async Task HandleTimelineBackfillAsync(AppDbContext dbContext, IFeedService feedService, TimelineBackfillJobPayload payload, CancellationToken cancellationToken)
    {
        var recentTweets = await dbContext.Tweets
            .Where(tweet => tweet.UserId == payload.FolloweeUserId)
            .OrderByDescending(tweet => tweet.CreatedAt)
            .ThenByDescending(tweet => tweet.Id)
            .Take(Math.Max(1, _options.BackfillTweetCount))
            .Select(tweet => new { tweet.Id, tweet.CreatedAt })
            .ToListAsync(cancellationToken);

        if (recentTweets.Count == 0)
        {
            return;
        }

        var tweetIds = recentTweets.Select(tweet => tweet.Id).ToList();
        var existingTweetIds = await dbContext.TimelineEntries
            .Where(entry => entry.OwnerUserId == payload.FollowerUserId && tweetIds.Contains(entry.TweetId))
            .Select(entry => entry.TweetId)
            .ToListAsync(cancellationToken);

        var entries = recentTweets
            .Where(tweet => !existingTweetIds.Contains(tweet.Id))
            .Select(tweet => new TimelineEntry
            {
                OwnerUserId = payload.FollowerUserId,
                ActorUserId = payload.FolloweeUserId,
                TweetId = tweet.Id,
                CreatedAt = tweet.CreatedAt
            })
            .ToList();

        if (entries.Count > 0)
        {
            dbContext.TimelineEntries.AddRange(entries);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await feedService.InvalidateHomeFeedsAsync([payload.FollowerUserId], cancellationToken);
    }
}
