// ==========================================================================
//  Notifo.io
// ==========================================================================
//  Copyright (c) Sebastian Stehle
//  All rights reserved. Licensed under the MIT license.
// ==========================================================================

using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Notifo.Domain.Apps;
using Notifo.Domain.Identity;
using Notifo.Infrastructure.Collections;
using Notifo.Infrastructure.Security;

namespace Notifo.Pipeline;

public class AppResolverTests
{
    private const string AppId = "app1";
    private const string OtherAppId = "app2";
    private readonly IAppStore appStore = A.Fake<IAppStore>();
    private readonly AppResolver sut = new AppResolver();

    [Theory]
    [InlineData(NotifoRoles.AppAdmin, NotifoRoles.AppAdmin)]
    [InlineData(NotifoRoles.AppAdmin, NotifoRoles.AppUser)]
    [InlineData(NotifoRoles.AppAdmin, NotifoRoles.AppWebManager)]
    [InlineData(NotifoRoles.AppWebManager, NotifoRoles.AppWebManager)]
    public async Task Should_allow_api_key_for_own_app(string role, string requiredRole)
    {
        var (called, result) = await ExecuteAsync(requiredRole, AppId, ApiKeyClaims(AppId, role));

        Assert.True(called);
        Assert.Null(result);
    }

    [Theory]
    [InlineData(NotifoRoles.AppAdmin)]
    [InlineData(NotifoRoles.AppUser)]
    [InlineData(NotifoRoles.AppWebManager)]
    public async Task Should_forbid_api_key_of_other_app(string requiredRole)
    {
        var (called, result) = await ExecuteAsync(requiredRole, AppId, ApiKeyClaims(OtherAppId, NotifoRoles.AppAdmin));

        Assert.False(called);
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task Should_not_treat_admin_api_key_as_owner()
    {
        var (called, result) = await ExecuteAsync(NotifoRoles.AppOwner, AppId, ApiKeyClaims(AppId, NotifoRoles.AppAdmin));

        Assert.False(called);
        Assert.IsType<ForbidResult>(result);
    }

    [Theory]
    [InlineData(NotifoRoles.AppOwner, NotifoRoles.AppOwner, true)]
    [InlineData(NotifoRoles.AppOwner, NotifoRoles.AppAdmin, true)]
    [InlineData(NotifoRoles.AppAdmin, NotifoRoles.AppAdmin, true)]
    [InlineData(NotifoRoles.AppAdmin, NotifoRoles.AppOwner, false)]
    [InlineData(NotifoRoles.AppWebManager, NotifoRoles.AppAdmin, false)]
    public async Task Should_check_role_of_contributor(string role, string requiredRole, bool expected)
    {
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, "user1") };

        var (called, result) = await ExecuteAsync(requiredRole, AppId, claims, role);

        Assert.Equal(expected, called);
        Assert.Equal(expected, result == null);
    }

    [Fact]
    public async Task Should_allow_user_key_without_app_in_route()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "app1_user1"),
            new Claim(DefaultClaimTypes.AppId, AppId)
        };

        var (called, result) = await ExecuteAsync(NotifoRoles.AppUser, null, claims);

        Assert.True(called);
        Assert.Null(result);
    }

    [Fact]
    public async Task Should_forbid_if_app_cannot_be_resolved()
    {
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, "user1") };

        var (called, result) = await ExecuteAsync(NotifoRoles.AppAdmin, null, claims);

        Assert.False(called);
        Assert.IsType<ForbidResult>(result);
    }

    private static Claim[] ApiKeyClaims(string appId, string role)
    {
        return
        [
            new Claim(DefaultClaimTypes.AppId, appId),
            new Claim(DefaultClaimTypes.AppRole, role)
        ];
    }

    private async Task<(bool Called, IActionResult? Result)> ExecuteAsync(string requiredRole, string? routeAppId, Claim[] claims, string? contributorRole = null)
    {
        var app = new App(AppId, default);

        if (contributorRole != null)
        {
            app = app with
            {
                Contributors = new Dictionary<string, string>
                {
                    ["user1"] = contributorRole
                }.ToReadonlyDictionary()
            };
        }

        A.CallTo(() => appStore.GetAsync(AppId, A<CancellationToken>._))
            .Returns(app);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(appStore).BuildServiceProvider(),
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
        };

        var routeData = new RouteData();

        if (routeAppId != null)
        {
            routeData.Values["appId"] = routeAppId;
        }

        var actionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = [new AutorizeAppUserAttribute(requiredRole)]
        };

        var actionContext = new ActionContext(httpContext, routeData, actionDescriptor);
        var called = false;
        var context = new ActionExecutingContext(actionContext, [], new Dictionary<string, object?>(), this);

        await sut.OnActionExecutionAsync(context, () =>
        {
            called = true;

            return Task.FromResult(new ActionExecutedContext(actionContext, [], this));
        });

        return (called, context.Result);
    }
}
