using System;
using System.Collections.Generic;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using ReportGenerator.Controllers;
using ReportGenerator.OzmaDBApi;
using ReportGenerator.Services;
using Xunit;

namespace OzmaReportGenerator.Tests
{
    public class InstancesApiControllerTests
    {
        /// <summary>Only the user "admin" has rights.</summary>
        private sealed class FakeChecker : IOzmaPermissionsChecker
        {
            public bool Fails { get; init; }

            public Task<PermissionsResponse?> GetPermissions(HttpContext context, string instanceName)
            {
                if (Fails) throw new Exception("connection refused");
                var isAdmin = context.User.FindFirstValue(ClaimTypes.NameIdentifier) == "admin";
                return Task.FromResult<PermissionsResponse?>(
                    new PermissionsResponse { ResponseCode = HttpStatusCode.OK, IsAdmin = isAdmin });
            }
        }

        private static async Task<int> CountInstances(IOzmaPermissionsChecker checker, IMemoryCache cache, string user)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["OzmaDBSettings:ForceInstance"] = "test" })
                .Build();
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user) }, "test");
            var httpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
            // ASP.NET stores only the number of chunks in the main cookie when the ticket is large.
            httpContext.Request.Headers.Cookie = ".AspNetCore.Cookies=chunks-2";
            var controller = new InstancesApiController(configuration, checker, cache, NullLogger<InstancesApiController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext },
            };

            var result = Assert.IsType<OkObjectResult>(await controller.GetInstances());
            return ((JArray)JObject.FromObject(result.Value!)["instances"]!).Count;
        }

        [Fact]
        public async Task CachedRights_AreNotSharedBetweenUsers()
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var checker = new FakeChecker();

            Assert.Equal(1, await CountInstances(checker, cache, "admin"));
            Assert.Equal(0, await CountInstances(checker, cache, "other"));
            Assert.Equal(1, await CountInstances(checker, cache, "admin"));
        }

        [Fact]
        public async Task BrokenInstance_IsSkipped()
        {
            var cache = new MemoryCache(new MemoryCacheOptions());

            Assert.Equal(0, await CountInstances(new FakeChecker { Fails = true }, cache, "admin"));
        }
    }
}
