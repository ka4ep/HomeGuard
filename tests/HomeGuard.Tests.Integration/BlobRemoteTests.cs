using System.Collections.Concurrent;
using System.Text;
using FluentAssertions;
using HomeGuard.Domain.Entities;
using HomeGuard.Infrastructure.Blob;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HomeGuard.Tests.Integration;

/// <summary>Uploads against a tiny WebDAV server that is as strict about folders as NextCloud.</summary>
public sealed class BlobRemoteTests
{
    [Fact]
    public async Task Files_with_the_same_name_are_kept_apart_and_can_be_read_back_and_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = new ConcurrentDictionary<string, byte[]>();
        await using var server = await StartWebDavAsync(files);
        var local = Directory.CreateTempSubdirectory("homeguard-blob-");

        try
        {
            var storage = new BlobStorageService(
                Options.Create(new BlobStorageOptions
                {
                    LocalPath = local.FullName,
                    NextCloudBaseUrl = server.Urls.Single() + "/dav",
                    NextCloudUser = "u",
                    NextCloudPassword = "p",
                }),
                NullLogger<BlobStorageService>.Instance);

            var owner  = Guid.NewGuid();
            var first  = await StoreAsync(storage, owner, "first", ct);
            var second = await StoreAsync(storage, owner, "second", ct);
            files.Should().HaveCount(2);

            // The disk is gone: only NextCloud can answer now.
            Directory.Delete(local.FullName, recursive: true);
            (await ReadAsync(storage, first, ct)).Should().Be("first");
            (await ReadAsync(storage, second, ct)).Should().Be("second");

            await storage.DeleteAsync(first, ct);
            files.Should().ContainSingle();
        }
        finally
        {
            if (local.Exists) try { local.Delete(recursive: true); } catch (DirectoryNotFoundException) { }
        }
    }

    private static async Task<BlobEntry> StoreAsync(
        BlobStorageService storage, Guid owner, string text, CancellationToken ct)
    {
        const string name = "чек #1 за июль?.jpg";
        using var data = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var path = await storage.SaveLocallyAsync(data, "receipt.jpg", "image/jpeg", ct);
        var blob = BlobEntry.CreateLocal(owner, "Contract", name, "image/jpeg", data.Length, path);

        var remote = await storage.SyncToRemoteAsync(blob, ct);
        remote.Should().StartWith($"HomeGuard/blobs/{owner}/");
        blob.MarkSynced(remote!);
        return blob;
    }

    private static async Task<string> ReadAsync(BlobStorageService storage, BlobEntry blob, CancellationToken ct)
    {
        using var reader = new StreamReader(await storage.ReadAsync(blob, ct));
        return await reader.ReadToEndAsync(ct);
    }

    private static async Task<WebApplication> StartWebDavAsync(ConcurrentDictionary<string, byte[]> files)
    {
        var folders = new ConcurrentDictionary<string, bool> { ["/dav"] = true };
        var app = WebApplication.CreateSlimBuilder().Build();
        app.Urls.Add("http://127.0.0.1:0");

        app.Run(async ctx =>
        {
            var path   = ctx.Request.Path.Value!.TrimEnd('/');
            var parent = path[..path.LastIndexOf('/')];

            ctx.Response.StatusCode = ctx.Request.Method switch
            {
                "MKCOL" when folders.ContainsKey(path)    => StatusCodes.Status405MethodNotAllowed,
                "MKCOL" when !folders.ContainsKey(parent) => StatusCodes.Status409Conflict,
                "MKCOL" => folders.TryAdd(path, true) ? StatusCodes.Status201Created : 500,
                "PUT" when !folders.ContainsKey(parent)   => StatusCodes.Status409Conflict,
                "PUT"    => StatusCodes.Status201Created,
                "DELETE" => files.TryRemove(path, out _) ? StatusCodes.Status204NoContent : 404,
                "GET"    => files.ContainsKey(path) ? StatusCodes.Status200OK : 404,
                _        => StatusCodes.Status501NotImplemented,
            };

            if (ctx.Request.Method == "PUT" && ctx.Response.StatusCode == StatusCodes.Status201Created)
            {
                using var body = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(body);
                files[path] = body.ToArray();
            }
            else if (ctx.Request.Method == "GET" && files.TryGetValue(path, out var content))
            {
                await ctx.Response.Body.WriteAsync(content);
            }
        });

        await app.StartAsync();
        return app;
    }
}
