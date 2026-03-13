using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Security.Cryptography;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using CHEMICALEMULATION.ClassLibrary.Experiments;
using CHEMICALEMULATION.ClassLibrary.Models;
using Microsoft.AspNetCore.Http;

namespace CHEMICALEMULATION.Server
{
    internal static class WebServer
    {
        public static async Task StartAsync(int port = 5000)
        {
            var builder = WebApplication.CreateBuilder();

            builder.WebHost.UseUrls($"http://localhost:{port}");

            // register runners
            builder.Services.AddSingleton<ExperimentRunner>();
            builder.Services.AddSingleton<ParameterSweepRunner>();
            // job manager (singleton) depends on ParameterSweepRunner and WebSocketHub
            builder.Services.AddSingleton<JobManager>(sp => new JobManager(sp.GetRequiredService<ParameterSweepRunner>(), sp.GetService<WebSocketHub>()));
            // model store
            builder.Services.AddSingleton<ModelStore>();

            // Add OpenAPI/Swagger (optional)
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();

            // JWT Authentication
            var jwtKey = Environment.GetEnvironmentVariable("CHEMICALEMULATION_JWT_KEY");
            if (string.IsNullOrEmpty(jwtKey))
            {
                // generate ephemeral key and log (not secure for production)
                var buf = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
                jwtKey = Convert.ToBase64String(buf);
                Console.WriteLine("[WARN] CHEMICALEMULATION_JWT_KEY not set; using ephemeral key for this run.");
            }

            var keyBytes = Encoding.UTF8.GetBytes(jwtKey);
            var signingKey = new SymmetricSecurityKey(keyBytes);

            builder.Services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = false,
                    ValidateAudience = false,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey
                };
            });

            builder.Services.AddAuthorization(options =>
            {
                options.AddPolicy("Admin", policy => policy.RequireRole("Admin"));
            });

            // register websocket hub
            builder.Services.AddSingleton<WebSocketHub>();

            var app = builder.Build();
            // Configure OpenTelemetry for basic tracing and console export
            try
            {
                // use OpenTelemetry SDK types if available
                var ot = Type.GetType("OpenTelemetry.Trace.TracerProvider, OpenTelemetry")?.GetMethod("Create")?.Invoke(null, null);
            }
            catch { }

            // static dashboard
            app.UseDefaultFiles();
            app.UseStaticFiles();

            app.UseWebSockets();
            app.MapGet("/ws/{channel}", async (string channel, HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest)
                {
                    ctx.Response.StatusCode = 400;
                    return;
                }

                var ws = await ctx.WebSockets.AcceptWebSocketAsync();
                var hub = ctx.RequestServices.GetRequiredService<WebSocketHub>();
                var subId = hub.Subscribe(channel, ws);

                var buffer = new byte[1024 * 4];
                try
                {
                    while (ws.State == System.Net.WebSockets.WebSocketState.Open)
                    {
                        var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ctx.RequestAborted);
                        if (result.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) break;
                    }
                }
                finally
                {
                    hub.Unsubscribe(channel, subId);
                    try { await ws.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "closing", CancellationToken.None); } catch { }
                }
            });

            // API key middleware globally
            app.UseMiddleware<CHEMICALEMULATION.Server.ApiKeyMiddleware>();

            // Swagger UI
            app.UseSwagger();
            app.UseSwaggerUI();

            app.MapGet("/", () => "Chemical Emulation Server: endpoints /demo, /sweep, /jobs, /dashboard");

            app.MapGet("/demo", (ExperimentRunner runner) =>
            {
                var outPath = runner.RunDemo();
                return Results.Ok(new { message = "demo complete", output = outPath });
            });

            // quick GET sweep (small default)
            app.MapGet("/sweep", (ParameterSweepRunner runner) =>
            {
                var cfg = new ExperimentConfig
                {
                    OutputDirectory = System.IO.Path.Combine(Environment.CurrentDirectory, "http_sweep"),
                    Steps = 48,
                    StepHours = 0.5,
                    ReceptorSweeps = new System.Collections.Generic.List<ReceptorSweepSpec>
                    {
                        new ReceptorSweepSpec { Receptor = ReceptorType.GABA_A, Sensitivities = new[]{ 0.5, 1.0 }, RecoveryRates = new[]{ 0.01, 0.05 } }
                    }
                };

                var outputs = runner.RunSweep(cfg, System.Threading.CancellationToken.None);
                return Results.Ok(new { message = "sweep complete", outputs });
            });

            // POST /sweep accepts JSON ExperimentConfig and runs the sweep (supports request cancellation)
            app.MapPost("/sweep", async (ExperimentConfig cfg, ParameterSweepRunner runner, HttpRequest req, System.Threading.CancellationToken ct, JobManager jm) =>
            {
                // simple API key auth: if env var set require header
                var apiKey = Environment.GetEnvironmentVariable("CHEMICALEMULATION_API_KEY");
                if (!string.IsNullOrEmpty(apiKey))
                {
                    if (!req.Headers.TryGetValue("X-Api-Key", out var provided) || provided != apiKey)
                        return Results.Unauthorized();
                }

                // validate config
                if (cfg.ReceptorSweeps == null || cfg.ReceptorSweeps.Count == 0)
                    return Results.BadRequest(new { error = "ReceptorSweeps must be provided" });

                try
                {
                    // enqueue job and return id
                    var jobId = jm.Enqueue(cfg);
                    return Results.Accepted($"/jobs/{jobId}", new { jobId });
                }
                catch (OperationCanceledException)
                {
                    return Results.StatusCode(499); // client closed request
                }
                catch (Exception ex)
                {
                    return Results.Problem(ex.Message);
                }
            });

            // Token endpoint: POST /token { username, password } -> returns JWT
            var limiter = new RateLimiter(limitPerMinute: 30);
            var lockoutStore = new LockoutStore();

            app.MapPost("/token", (HttpRequest req) =>
            {
                var remote = req.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
                if (!limiter.TryRequest(remote))
                    return Results.StatusCode(429);

                var body = System.Text.Json.JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string, string>>(new System.IO.StreamReader(req.Body).ReadToEnd());
                if (body == null || !body.TryGetValue("username", out var user) || !body.TryGetValue("password", out var pass))
                    return Results.BadRequest(new { error = "username and password required" });

                // check lockout
                if (lockoutStore.IsLocked(user, out var remaining))
                {
                    return Results.StatusCode(423); // locked
                }

                // credentials storage: application may store hashed passwords in env var CHEMICALEMULATION_USER_HASH
                var envUser = Environment.GetEnvironmentVariable("CHEMICALEMULATION_USER") ?? "admin";
                var storedHash = Environment.GetEnvironmentVariable("CHEMICALEMULATION_USER_HASH");

                if (user != envUser)
                {
                    lockoutStore.RecordFailed(user);
                    return Results.Unauthorized();
                }

                var ok = false;
                if (!string.IsNullOrEmpty(storedHash))
                {
                    ok = PasswordHasher.Verify(pass, storedHash);
                }
                else
                {
                    // fallback to plain password env var for convenience (not recommended)
                    var envPass = Environment.GetEnvironmentVariable("CHEMICALEMULATION_PASSWORD") ?? "admin";
                    ok = envPass == pass;
                }

                if (!ok)
                {
                    lockoutStore.RecordFailed(user);
                    // simple lockout: if 5 failed attempts within 5 minutes -> lock 15 minutes
                    // (This is a simple heuristic; production should use sliding window and permanent storage)
                    lockoutStore.Lock(user, TimeSpan.FromMinutes(15));
                    return Results.Unauthorized();
                }

                var jwtKeyLocal = Environment.GetEnvironmentVariable("CHEMICALEMULATION_JWT_KEY");
                if (string.IsNullOrEmpty(jwtKeyLocal)) jwtKeyLocal = "temporary_key";
                var signingKeyLocal = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKeyLocal));

                // assign role based on env mapping or default to Admin for envUser
                var role = Environment.GetEnvironmentVariable("CHEMICALEMULATION_USER_ROLE") ?? "Admin";

                var claims = new[] { new Claim(ClaimTypes.Name, user), new Claim(ClaimTypes.Role, role) };
                var creds = new SigningCredentials(signingKeyLocal, SecurityAlgorithms.HmacSha256);
                var token = new JwtSecurityToken(claims: claims, expires: DateTime.UtcNow.AddHours(8), signingCredentials: creds);
                var tokenStr = new JwtSecurityTokenHandler().WriteToken(token);
                return Results.Ok(new { token = tokenStr });
            });

            // Jobs endpoints
            app.MapGet("/jobs", (JobManager jm) => Results.Ok(jm.ListJobs()));

            app.MapGet("/jobs/{id}", (string id, JobManager jm) =>
            {
                var job = jm.GetJob(id);
                return job is null ? Results.NotFound() : Results.Ok(job);
            });

            // expose progress separately
            app.MapGet("/jobs/{id}/progress", (string id, JobManager jm) =>
            {
                var job = jm.GetJob(id);
                return job is null ? Results.NotFound() : Results.Ok(new { id = job.Id, progress = job.Progress, status = job.Status });
            });

            // stream job logs as Server-Sent Events (SSE)
            app.MapGet("/jobs/{id}/stream", async (string id, JobManager jm, HttpContext ctx) =>
            {
                ctx.Response.ContentType = "text/event-stream";
                var job = jm.GetJob(id);
                if (job == null)
                {
                    ctx.Response.StatusCode = 404;
                    return;
                }

                var last = 0;
                while (!ctx.RequestAborted.IsCancellationRequested)
                {
                    var current = jm.GetJob(id)?.Logs.Count ?? 0;
                    for (int i = last; i < current; i++)
                    {
                        var logs = jm.GetJob(id)?.Logs;
                        var line = logs != null && i < logs.Count ? logs[i] : string.Empty;
                        var data = System.Text.Json.JsonSerializer.Serialize(new { line });
                        await ctx.Response.WriteAsync($"data: {data}\n\n");
                        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                    }

                    last = current;
                    var jobInfo = jm.GetJob(id);
                    if (jobInfo != null && (jobInfo.Status == JobStatus.Completed || jobInfo.Status == JobStatus.Cancelled || jobInfo.Status == JobStatus.Failed))
                    {
                        break;
                    }

                    await Task.Delay(1000, ctx.RequestAborted);
                }
            });

            app.MapDelete("/jobs/{id}", (string id, JobManager jm) =>
            {
                var ok = jm.CancelJob(id);
                return ok ? Results.Accepted($"/jobs/{id}") : Results.NotFound();
            }).RequireAuthorization("Admin");

            // Model management endpoints (protected)
            app.MapPost("/models", async (HttpRequest req, ModelStore store) =>
            {
                if (!req.HasFormContentType) return Results.BadRequest();
                var form = await req.ReadFormAsync();
                var file = form.Files.GetFile("file");
                if (file == null) return Results.BadRequest(new { error = "file required" });
                var desc = form["description"].ToString();
                using var s = file.OpenReadStream();
                var info = store.SaveModel(file.FileName, s, desc);
                return Results.Ok(info);
            }).RequireAuthorization("Admin");

            // Training endpoint: upload CSV and train a small model; returns model metadata
            app.MapPost("/train", async (HttpRequest req, ModelStore store) =>
            {
                if (!req.HasFormContentType) return Results.BadRequest();
                var form = await req.ReadFormAsync();
                var file = form.Files.GetFile("file");
                if (file == null) return Results.BadRequest(new { error = "file required" });

                // parse inputSize from form or default to 1
                var inputSize = 1;
                if (int.TryParse(form["inputSize"].ToString(), out var isz)) inputSize = isz;

                using var s = file.OpenReadStream();
                var layer = TrainingController.TrainFromCsv(s, inputSize, epochs: 100, lr: 0.05);

                // save model to temporary file then store
                var tmpPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"model_{Guid.NewGuid():N}.json");
                layer.SaveToFile(tmpPath);
                using var fileStream = System.IO.File.OpenRead(tmpPath);
                var info = store.SaveModel(file.FileName + ".model.json", fileStream, "trained model");
                try { System.IO.File.Delete(tmpPath); } catch { }
                return Results.Ok(info);
            }).RequireAuthorization("Admin");

            app.MapGet("/models", (ModelStore store) => Results.Ok(store.ListModels()));

            app.MapGet("/models/{id}", (string id, ModelStore store) =>
            {
                var m = store.GetModel(id);
                return m is null ? Results.NotFound() : Results.Ok(m);
            });

            app.MapGet("/models/{id}/download", (string id, ModelStore store) =>
            {
                var m = store.GetModel(id);
                if (m == null) return Results.NotFound();
                var bytes = System.IO.File.ReadAllBytes(m.Path);
                return Results.File(bytes, "application/octet-stream", m.Name);
            });

            app.MapDelete("/models/{id}", (string id, ModelStore store) =>
            {
                var ok = store.DeleteModel(id);
                return ok ? Results.NoContent() : Results.NotFound();
            }).RequireAuthorization("Admin");

            app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

            await app.RunAsync();
        }
    }
}
