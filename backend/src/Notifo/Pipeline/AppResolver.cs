// ==========================================================================
//  Notifo.io
// ==========================================================================
//  Copyright (c) Sebastian Stehle
//  All rights reserved. Licensed under the MIT license.
// ==========================================================================

using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Notifo.Domain.Apps;
using Notifo.Domain.Identity;
using Notifo.Infrastructure.Security;

namespace Notifo.Pipeline;

public sealed class AppResolver : IAsyncActionFilter
{
    private sealed class AppFeature : IAppFeature
    {
        public App App { get; init; }
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var appPermission = context.ActionDescriptor.EndpointMetadata.OfType<AutorizeAppUserAttribute>().FirstOrDefault();
        if (appPermission == null)
        {
            await next();
            return;
        }

        string? appId;
        if (context.RouteData.Values.TryGetValue("appId", out var appIdValue))
        {
            appId = appIdValue?.ToString();

            if (string.IsNullOrWhiteSpace(appId))
            {
                context.Result = new NotFoundResult();
                return;
            }
        }
        else
        {
            appId = context.HttpContext.User.AppId();
        }

        // Without an app the required roles cannot be verified.
        if (string.IsNullOrWhiteSpace(appId))
        {
            context.Result = new ForbidResult();
            return;
        }

        var appStore = context.HttpContext.RequestServices.GetRequiredService<IAppStore>();

        var app = await appStore.GetAsync(appId, context.HttpContext.RequestAborted);
        if (app == null)
        {
            context.Result = new NotFoundResult();
            return;
        }

        var currentRoles = GetRoles(app, context.HttpContext.User);
        if (currentRoles.Count == 0 || !appPermission.RequiredAppRoles.Any(x => currentRoles.Contains(x)))
        {
            context.Result = new ForbidResult();
            return;
        }

        context.HttpContext.Features.Set<IAppFeature>(new AppFeature { App = app });

        await next();
    }

    private static HashSet<string> GetRoles(App app, ClaimsPrincipal user)
    {
        // The host admin and the app admin role only differ by casing.
        var roles = new HashSet<string>(StringComparer.Ordinal);

        // The claims of an API key are only valid for the app of the key.
        var isAppOfUser = string.Equals(app.Id, user.AppId(), StringComparison.OrdinalIgnoreCase);

        var subject = user.Sub();
        if (subject != null)
        {
            if (app.Contributors.TryGetValue(subject, out var role) && !string.IsNullOrWhiteSpace(role))
            {
                roles.Add(role);
            }
            else if (isAppOfUser)
            {
                roles.Add(NotifoRoles.AppUser);
            }
        }

        if (isAppOfUser)
        {
            foreach (var claim in user.Claims)
            {
                if (claim.Type == DefaultClaimTypes.AppRole)
                {
                    roles.Add(claim.Value);
                }
            }
        }

        if (roles.Contains(NotifoRoles.HostAdmin))
        {
            roles.Add(NotifoRoles.AppOwner);
        }

        if (roles.Contains(NotifoRoles.AppOwner))
        {
            roles.Add(NotifoRoles.AppAdmin);
        }

        if (roles.Contains(NotifoRoles.AppAdmin))
        {
            roles.Add(NotifoRoles.AppUser);
            roles.Add(NotifoRoles.AppWebManager);
        }

        return roles;
    }
}
