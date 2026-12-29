using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HomeGuard.Tests.Integration;

/// <summary>The real API on a throwaway database. Production, so no developer settings apply.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string Origin = "https://homeguard.test";
    public const string FeedToken = "feed-secret";

    private readonly string _dir =
        Directory.CreateTempSubdirectory("homeguard-tests-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        // Pooling=False releases the file so the directory can be deleted afterwards.
        builder.UseSetting("ConnectionStrings:DefaultConnection",
            $"Data Source={Path.Combine(_dir, "test.db")};Pooling=False");
        builder.UseSetting("Calendar:FeedToken", FeedToken);
        builder.UseSetting("Blob:LocalPath", Path.Combine(_dir, "blobs"));
        builder.UseSetting("Fido2:ServerDomain", "homeguard.test");
        builder.UseSetting("Fido2:Origins:0", Origin);
    }

    public HttpClient NewBrowser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri(Origin),
    });

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* a leftover temp directory is harmless */ }
        GC.SuppressFinalize(this);
    }
}
