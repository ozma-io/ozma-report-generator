using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ReportGenerator.Models.Api;
using ReportGenerator.OzmaDBApi;
using ReportGenerator.Services;

namespace ReportGenerator.Filters
{
    /// <summary>
    /// Authorizes API requests with an OzmaDB access token instead of the cookie/OIDC scheme,
    /// so that machine clients get a JSON error rather than a login redirect.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class OzmaAdminAttribute : Attribute, IAsyncAuthorizationFilter
    {
        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            if (!context.RouteData.Values.TryGetValue("instanceName", out var raw)
                || raw is not string instanceName
                || string.IsNullOrEmpty(instanceName))
            {
                context.Result = new ObjectResult(new ApiError("bad_request", "No instance name in route")) { StatusCode = 400 };
                return;
            }

            if (!OzmaDBApiConnector.IsValidInstanceName(instanceName))
            {
                context.Result = new ObjectResult(new ApiError("bad_request", "Invalid instance name")) { StatusCode = 400 };
                return;
            }

            var checker = context.HttpContext.RequestServices.GetRequiredService<IOzmaPermissionsChecker>();
            PermissionsResponse? permissions;
            try
            {
                permissions = await checker.GetPermissions(context.HttpContext, instanceName);
            }
            catch (Exception e)
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OzmaAdminAttribute>>();
                logger.LogError(e, "Failed to check permissions for instance {Instance}", instanceName);
                context.Result = new ObjectResult(new ApiError("bad_gateway", "Failed to check permissions in OzmaDB")) { StatusCode = 502 };
                return;
            }

            if (permissions == null || permissions.ResponseCode == HttpStatusCode.Unauthorized)
            {
                context.Result = new ObjectResult(new ApiError("unauthorized", "Valid OzmaDB access token required")) { StatusCode = 401 };
                return;
            }

            if (!permissions.IsAdmin)
            {
                context.Result = new ObjectResult(new ApiError("forbidden", "User has no admin rights for instance " + instanceName)) { StatusCode = 403 };
            }
        }
    }
}
