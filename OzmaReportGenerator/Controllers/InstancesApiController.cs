using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ReportGenerator.Models.Api;
using ReportGenerator.Repositories;
using ReportGenerator.Services;

namespace ReportGenerator.Controllers
{
    [ApiController]
    public sealed class InstancesApiController : ControllerBase
    {
        private readonly IConfiguration configuration;
        private readonly IOzmaPermissionsChecker permissionsChecker;
        private readonly IMemoryCache cache;
        private readonly ILogger<InstancesApiController> logger;

        public InstancesApiController(
            IConfiguration configuration,
            IOzmaPermissionsChecker permissionsChecker,
            IMemoryCache cache,
            ILogger<InstancesApiController> logger)
        {
            this.configuration = configuration;
            this.permissionsChecker = permissionsChecker;
            this.cache = cache;
            this.logger = logger;
        }

        [HttpGet]
        [Route("api/instances")]
        public async Task<IActionResult> GetInstances()
        {
            try
            {
                var names = new List<string>();
                var forced = configuration.GetValue<string>("OzmaDBSettings:ForceInstance");
                if (!string.IsNullOrEmpty(forced))
                {
                    names.Add(forced);
                }
                else
                {
                    using var repository = new InstanceRepository(configuration);
                    names = await repository.LoadAllInstanceNames();
                }

                var allowed = new List<string>();
                // The first check may refresh the token, and only one request can do that. The rest run in parallel.
                var isAdmin = new List<bool>();
                if (names.Count > 0) isAdmin.Add(await IsAdminFor(names[0]));
                isAdmin.AddRange(await Task.WhenAll(names.Skip(1).Select(IsAdminFor)));
                for (var i = 0; i < names.Count; i++)
                {
                    if (isAdmin[i]) allowed.Add(names[i]);
                }
                return Ok(new { instances = allowed });
            }
            catch (Exception e)
            {
                logger.LogError(e, "Failed to list instances");
                var msg = e.InnerException != null ? e.InnerException.Message : e.Message;
                return StatusCode(500, new ApiError("internal", msg));
            }
        }

        private async Task<bool> IsAdminFor(string instanceName)
        {
            var user = UserKey();
            var cacheKey = "instance-admin:" + instanceName + ":" + user;
            if (user != null && cache.TryGetValue(cacheKey, out bool cached)) return cached;

            bool isAdmin;
            try
            {
                var permissions = await permissionsChecker.GetPermissions(HttpContext, instanceName);
                isAdmin = permissions != null
                          && permissions.ResponseCode != HttpStatusCode.Unauthorized
                          && permissions.IsAdmin;
            }
            catch (Exception e)
            {
                // One broken instance must not hide the others.
                logger.LogError(e, "Failed to check permissions for instance {Instance}", instanceName);
                return false;
            }

            if (user != null) cache.Set(cacheKey, isAdmin, TimeSpan.FromSeconds(60));
            return isAdmin;
        }

        /// <summary>
        /// Identifies the user in the cache, null when it is unknown and nothing can be cached.
        /// Cookie values don't work for this: large cookies are split into chunks, and the main one only has their count.
        /// </summary>
        private string? UserKey()
        {
            var header = Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrEmpty(header))
                return "token:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(header)));

            var id = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            return string.IsNullOrEmpty(id) ? null : "user:" + id;
        }
    }
}
