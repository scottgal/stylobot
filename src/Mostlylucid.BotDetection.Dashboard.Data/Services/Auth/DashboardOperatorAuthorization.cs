using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Mostlylucid.BotDetection.UI.Configuration;

namespace Mostlylucid.BotDetection.UI.Services.Auth;

internal static class DashboardOperatorAuthorization
{
    internal const string PolicyName = "stylobot-dashboard-operator";

    internal static async Task<bool> AuthorizeAsync(HttpContext context, StyloBotDashboardOptions options)
    {
        var authentication = context.RequestServices?.GetService<IAuthenticationService>();
        var authorization = context.RequestServices?.GetService<IAuthorizationService>();
        if (authentication is null || authorization is null) return false;

        var result = await authentication.AuthenticateAsync(context, IdentityConstants.BearerScheme);
        if (result.None)
            result = await authentication.AuthenticateAsync(context, IdentityConstants.ApplicationScheme);
        if (!result.Succeeded || result.Principal is null) return false;

        context.User = result.Principal;
        if (!(await authorization.AuthorizeAsync(context.User, context, PolicyName)).Succeeded)
            return false;
        if (options.AuthorizationFilter is not null && !await options.AuthorizationFilter(context))
            return false;
        return string.IsNullOrEmpty(options.RequireAuthorizationPolicy)
            || (await authorization.AuthorizeAsync(context.User, context, options.RequireAuthorizationPolicy)).Succeeded;
    }
}
