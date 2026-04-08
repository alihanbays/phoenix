using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Tests;

public sealed class SocialPlatformFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"twitter-clone-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configurationBuilder) =>
        {
            configurationBuilder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["ConnectionStrings:Default"] = $"Data Source={_databasePath}",
                ["Cache:Provider"] = "Memory",
                ["Auth:Issuer"] = "TwitterClone.Tests",
                ["Auth:Audience"] = "TwitterClone.Tests.Client",
                ["Auth:JwtKey"] = "tests-only-jwt-key-with-enough-length-1234567890",
                ["Jobs:PollIntervalSeconds"] = "1",
                ["Jobs:FanoutBatchSize"] = "50",
                ["Seed:Enabled"] = "false"
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }
}
