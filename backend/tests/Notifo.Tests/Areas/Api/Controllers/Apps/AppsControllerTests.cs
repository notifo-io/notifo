// ==========================================================================
//  Notifo.io
// ==========================================================================
//  Copyright (c) Sebastian Stehle
//  All rights reserved. Licensed under the MIT license.
// ==========================================================================

using System.Reflection;
using Notifo.Domain.Identity;
using Notifo.Pipeline;

namespace Notifo.Areas.Api.Controllers.Apps;

public class AppsControllerTests
{
    [Theory]
    [InlineData(nameof(AppsController.PostContributor))]
    [InlineData(nameof(AppsController.DeleteContributor))]
    public void Should_only_allow_owners_to_manage_contributors(string action)
    {
        var attribute = typeof(AppsController).GetMethod(action)!.GetCustomAttribute<AutorizeAppUserAttribute>();

        Assert.Equal([NotifoRoles.AppOwner], attribute!.RequiredAppRoles);
    }
}
