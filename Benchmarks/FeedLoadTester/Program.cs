using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;

var options = LoadTesterOptions.Parse(args);
using var handler = new HttpClientHandler();
handler.UseCookies = false;

if (options.BaseUrl.StartsWith("https://localhost", StringComparison.OrdinalIgnoreCase))
{
    handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
}

using var httpClient = new HttpClient(handler)
{
    BaseAddress = new Uri(options.BaseUrl, UriKind.Absolute),
    Timeout = TimeSpan.FromSeconds(30)
};

Console.WriteLine($"Logging in as {options.Username} against {options.BaseUrl}");
var auth = await LoginAsync(httpClient, options);
httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

Console.WriteLine($"Starting load test: {options.Requests} requests at concurrency {options.Concurrency}");
var durations = new List<double>(options.Requests);
var failures = 0;
var totalStopwatch = Stopwatch.StartNew();
using var gate = new SemaphoreSlim(options.Concurrency);

var tasks = Enumerable.Range(0, options.Requests).Select(async _ =>
{
    await gate.WaitAsync();
    try
    {
        var stopwatch = Stopwatch.StartNew();
        var response = await httpClient.GetAsync("/api/feed/home?limit=20");
        stopwatch.Stop();

        lock (durations)
        {
            durations.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        if (!response.IsSuccessStatusCode)
        {
            Interlocked.Increment(ref failures);
        }
    }
    finally
    {
        gate.Release();
    }
});

await Task.WhenAll(tasks);
totalStopwatch.Stop();

durations.Sort();
var successCount = durations.Count - failures;
var requestsPerSecond = successCount / Math.Max(totalStopwatch.Elapsed.TotalSeconds, 0.001d);

Console.WriteLine();
Console.WriteLine("Results");
Console.WriteLine($"  Success: {successCount}");
Console.WriteLine($"  Failures: {failures}");
Console.WriteLine($"  Total time: {totalStopwatch.Elapsed.TotalSeconds:F2}s");
Console.WriteLine($"  Approx. RPS: {requestsPerSecond:F2}");
Console.WriteLine($"  p50 latency: {Percentile(durations, 0.50):F2} ms");
Console.WriteLine($"  p95 latency: {Percentile(durations, 0.95):F2} ms");
Console.WriteLine($"  max latency: {durations.DefaultIfEmpty().Max():F2} ms");

static double Percentile(IReadOnlyList<double> sortedValues, double percentile)
{
    if (sortedValues.Count == 0)
    {
        return 0;
    }

    var index = (int)Math.Ceiling(percentile * sortedValues.Count) - 1;
    return sortedValues[Math.Clamp(index, 0, sortedValues.Count - 1)];
}

static async Task<LoginResponse> LoginAsync(HttpClient httpClient, LoadTesterOptions options)
{
    var response = await httpClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(options.Username, options.Password));
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<LoginResponse>() ?? throw new InvalidOperationException("Login response was empty.");
}

sealed record LoadTesterOptions(string BaseUrl, string Username, string Password, int Requests, int Concurrency)
{
    public static LoadTesterOptions Parse(string[] args)
    {
        var values = args
            .Chunk(2)
            .Where(chunk => chunk.Length == 2 && chunk[0].StartsWith("--", StringComparison.Ordinal))
            .ToDictionary(chunk => chunk[0], chunk => chunk[1], StringComparer.OrdinalIgnoreCase);

        return new LoadTesterOptions(
            values.GetValueOrDefault("--base-url") ?? "https://localhost:5131",
            values.GetValueOrDefault("--username") ?? "ada",
            values.GetValueOrDefault("--password") ?? "Pass123$",
            ParseInt(values, "--requests", 100),
            ParseInt(values, "--concurrency", 10));
    }

    private static int ParseInt(IReadOnlyDictionary<string, string> values, string key, int fallback)
        => values.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;
}

sealed record LoginRequest(string Username, string Password);

sealed record LoginResponse(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken);
