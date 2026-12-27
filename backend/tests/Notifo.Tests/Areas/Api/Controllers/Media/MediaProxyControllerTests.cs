// ==========================================================================
//  Notifo.io
// ==========================================================================
//  Copyright (c) Sebastian Stehle
//  All rights reserved. Licensed under the MIT license.
// ==========================================================================

using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Notifo.Pipeline;
using Squidex.Assets;

namespace Notifo.Areas.Api.Controllers.Media;

public class MediaProxyControllerTests
{
    private const string Url = "https://notifo.io/image";
    private readonly IHttpClientFactory httpClientFactory = A.Fake<IHttpClientFactory>();
    private readonly MediaProxyController sut;

    public MediaProxyControllerTests()
    {
        sut = new MediaProxyController(A.Fake<IAssetStore>(), A.Fake<IAssetThumbnailGenerator>(), httpClientFactory)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
    }

    [Theory]
    [InlineData("image/png", "image/png")]
    [InlineData("image/svg+xml; charset=utf-8", "image/svg+xml")]
    public async Task Should_deliver_images_without_script_permissions(string contentType, string expected)
    {
        SetupResponse(contentType);

        var result = await sut.ProxyImage(Url);

        Assert.Equal(expected, Assert.IsType<FileCallbackResult>(result).ContentType);
        Assert.Equal("nosniff", sut.Response.Headers.XContentTypeOptions);
        Assert.Contains("sandbox", sut.Response.Headers.ContentSecurityPolicy.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/octet-stream")]
    [InlineData("application/xhtml+xml")]
    [InlineData("text/html")]
    [InlineData("text/html; charset=utf-8")]
    public async Task Should_deliver_placeholder_if_response_is_not_an_image(string? contentType)
    {
        SetupResponse(contentType);

        var result = await sut.ProxyImage(Url);

        Assert.Equal("~/Empty.png", Assert.IsType<VirtualFileResult>(result).FileName);
    }

    private void SetupResponse(string? contentType)
    {
        A.CallTo(() => httpClientFactory.CreateClient("Unsafe"))
            .ReturnsLazily(() => new HttpClient(new ResponseHandler(contentType)));
    }

    private sealed class ResponseHandler(string? contentType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes("<script>alert(1)</script>"));

            if (contentType != null)
            {
                content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }
}
