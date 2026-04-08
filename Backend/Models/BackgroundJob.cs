namespace TwitterClone.Models;

public enum BackgroundJobType
{
    TimelineFanout = 1,
    TimelineBackfill = 2
}

public enum BackgroundJobStatus
{
    Pending = 1,
    Processing = 2,
    Completed = 3,
    Failed = 4
}

public sealed class BackgroundJob
{
    public long Id { get; set; }

    public BackgroundJobType Type { get; set; }

    public BackgroundJobStatus Status { get; set; } = BackgroundJobStatus.Pending;

    public string PayloadJson { get; set; } = "{}";

    public int Attempts { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime AvailableAt { get; set; } = DateTime.UtcNow;

    public DateTime? ProcessedAt { get; set; }

    public string? LastError { get; set; }
}
