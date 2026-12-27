// ==========================================================================
//  Notifo.io
// ==========================================================================
//  Copyright (c) Sebastian Stehle
//  All rights reserved. Licensed under the MIT license.
// ==========================================================================

using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Notifo.Areas.Api.Controllers.Media.Dtos;
using Notifo.Infrastructure;
using Notifo.Infrastructure.Validation;
using Squidex.Assets;

namespace Notifo.Areas.Api.Controllers.Media;

[ApiExplorerSettings(GroupName = "Media")]
public sealed class MediaProxyController(
    IAssetStore assetStore,
    IAssetThumbnailGenerator assetThumbnailGenerator,
    IHttpClientFactory httpClientFactory)
    : MediaBaseController(assetStore, assetThumbnailGenerator)
{
    private static readonly HashSet<string> SafeHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        HeaderNames.Accept,
        HeaderNames.AcceptCharset,
        HeaderNames.AcceptEncoding,
        HeaderNames.AcceptLanguage,
        HeaderNames.CacheControl
    };

    /// <summary>
    /// Download a media object.
    /// </summary>
    /// <param name="url">The app id where the media belongs to.</param>
    /// <param name="query">Additional query parameters.</param>
    /// <response code="200">Media returned.</response>.
    /// <response code="404">Media or app not found.</response>.
    [HttpGet("api/assets/proxy")]
    [AllowAnonymous]
    public async Task<IActionResult> ProxyImage([FromQuery] string url, [FromQuery] MediaFileQueryDto? query = null)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new ValidationException("Invalid URL.");
        }

        using (var httpClient = httpClientFactory.CreateClient("Unsafe"))
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);

            foreach (var (key, value) in Request.Headers)
            {
                if (SafeHeaders.Contains(key))
                {
                    request.Headers.TryAddWithoutValidation(key, (IEnumerable<string?>)value);
                }
            }

            try
            {
                var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, HttpContext.RequestAborted);

                var mimeType = response.Content.Headers.ContentType?.MediaType;

                if (!response.IsSuccessStatusCode || !IsImage(mimeType))
                {
                    return new VirtualFileResult("~/Empty.png", "image/png");
                }

                // SVG images can contain scripts, which must not be executed when the URL is opened directly.
                Response.Headers[HeaderNames.ContentSecurityPolicy] = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
                Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";

                static bool IsImage([NotNullWhen(true)] string? mimeType)
                {
                    return mimeType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;
                }

                static string FileName(HttpContentHeaders headers)
                {
                    var fileName = headers.ContentDisposition?.FileName;

                    return fileName.OrDefault("file");
                }

                var source = new ResizeSource
                {
                    MimeType = mimeType,
                    FileId = url.Sha256Base64(),
                    FileName = FileName(response.Content.Headers),
                    FileSize = response.Content.Headers.ContentLength,
                    OpenRead = async (stream, context, ct) =>
                    {
                        await using (var sourceStream = await response.Content.ReadAsStreamAsync(ct))
                        {
                            await sourceStream.CopyToAsync(stream, ct);
                        }
                    }
                };

                return DeliverAssetAsync(source, query);
            }
            catch
            {
                return new VirtualFileResult("~/Empty.png", "image/png");
            }
        }
    }
}
