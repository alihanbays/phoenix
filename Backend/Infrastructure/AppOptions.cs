namespace TwitterClone.Infrastructure;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public string Provider { get; init; } = "Sqlite";
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string Issuer { get; init; } = "TwitterClone.Api";

    public string Audience { get; init; } = "TwitterClone.Client";

    public string JwtKey { get; init; } = "replace-with-env-backed-jwt-key-at-runtime";

    public int AccessTokenMinutes { get; init; } = 15;

    public int RefreshTokenDays { get; init; } = 14;
}

public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    public string Provider { get; init; } = "Memory";

    public string RedisConnection { get; init; } = "localhost:6379";

    public int DefaultTtlSeconds { get; init; } = 120;
}

public sealed class JobOptions
{
    public const string SectionName = "Jobs";

    public int PollIntervalSeconds { get; init; } = 2;

    public int MaxAttempts { get; init; } = 5;

    public int FanoutBatchSize { get; init; } = 200;

    public int BackfillTweetCount { get; init; } = 25;
}

public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public bool Enabled { get; init; } = true;

    public string DemoPassword { get; init; } = "Pass123$";
}
