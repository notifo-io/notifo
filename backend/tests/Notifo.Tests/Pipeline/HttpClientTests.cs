// ==========================================================================
//  Notifo.io
// ==========================================================================
//  Copyright (c) Sebastian Stehle
//  All rights reserved. Licensed under the MIT license.
// ==========================================================================

using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Notifo.Pipeline;

public sealed class HttpClientTests : IAsyncLifetime
{
    private WebApplication server;
    private int port;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();

        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        server = builder.Build();
        server.MapGet("/internal", () => "internal");
        server.MapGet("/redirect", () => Results.Redirect($"http://localhost:{port}/internal"));
        server.MapGet("/compressed", async context =>
        {
            context.Response.Headers.ContentEncoding = "gzip";

            await using var gzip = new GZipStream(context.Response.Body, CompressionMode.Compress);

            await gzip.WriteAsync(Encoding.UTF8.GetBytes("compressed"));
        });

        await server.StartAsync();

        port = new Uri(server.Urls.Single()).Port;
    }

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task Should_block_internal_hosts(string host)
    {
        using var httpClient = CreateClient();

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => httpClient.GetAsync($"http://{host}:{port}/internal"));

        Assert.Contains("blocked", ex.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Should_not_follow_redirects_by_default()
    {
        using var httpClient = CreateClient(("ssrf:whitelistedHosts:0", "127.0.0.1"));

        var response = await httpClient.GetAsync($"http://127.0.0.1:{port}/redirect");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    [Fact]
    public async Task Should_block_redirects_to_internal_hosts()
    {
        using var httpClient = CreateClient(("ssrf:whitelistedHosts:0", "127.0.0.1"), ("ssrf:allowAutoRedirect", "true"));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => httpClient.GetAsync($"http://127.0.0.1:{port}/redirect"));

        Assert.Contains("blocked", ex.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Should_decompress_response()
    {
        using var httpClient = CreateClient(("ssrf:whitelistedHosts:0", "127.0.0.1"));

        var response = await httpClient.GetStringAsync($"http://127.0.0.1:{port}/compressed");

        Assert.Equal("compressed", response);
    }

    private static HttpClient CreateClient(params (string Key, string Value)[] settings)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(x => x.Key, x => (string?)x.Value))
            .Build();

        var services = new ServiceCollection();

        services.AddMyHttpClients(config);

        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient("Unsafe");
    }
}
