using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using System;

namespace CHEMICALEMULATION.Server
{
    public sealed class ApiKeyMiddleware
    {
        private readonly RequestDelegate _next;

        public ApiKeyMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task Invoke(HttpContext context)
        {
            var apiKey = Environment.GetEnvironmentVariable("CHEMICALEMULATION_API_KEY");
            if (string.IsNullOrEmpty(apiKey))
            {
                // API key not configured; allow all
                await _next(context);
                return;
            }

            if (!context.Request.Headers.TryGetValue("X-Api-Key", out var provided) || provided != apiKey)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync("Unauthorized");
                return;
            }

            await _next(context);
        }
    }
}
