using Microsoft.AspNetCore.HttpOverrides;
using Uno.Api.Controllers;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;
using Uno.Api.Authentication;
using Npgsql;
using Dapper;
using Uno.Api.Hubs;
using Uno.Api.Rooms;

UnoApi.Build(args).Run();

public static class UnoApi
{
    private static bool DeploymentAuthorized(HttpContext context, IConfiguration config)
    {
        var secret = config["Deployment:ControlKey"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32) return false;
        var supplied = context.Request.Headers["X-Deployment-Key"].ToString();
        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(secret), System.Text.Encoding.UTF8.GetBytes(supplied));
    }

    public static WebApplication Build(string[] args, Action<IServiceCollection>? configureServices = null, bool browserTestHost = false)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddControllers().AddApplicationPart(typeof(Uno.Api.Controllers.RoomsController).Assembly);
        builder.Services.AddHttpClient("verification", client => client.Timeout = TimeSpan.FromSeconds(15));
        if (builder.Environment.IsProduction())
            Uno.Api.Authentication.ProductionConfiguration.Validate(builder.Configuration);
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var entry in builder.Configuration.GetSection("Security:TrustedProxies").GetChildren())
                if (System.Net.IPAddress.TryParse(entry.Value, out var ip)) options.KnownProxies.Add(ip);
            // Empty trust lists mean trust everyone in the middleware; disable forwarding instead.
            if (options.KnownProxies.Count == 0) options.ForwardedHeaders = ForwardedHeaders.None;
        });
        builder.Services.AddOpenApi();
        builder.Services.AddSwaggerGen();

        var configuredOrigins = builder.Configuration
            .GetSection("Cors:AllowedOrigins")
            .GetChildren()
            .Select(section => section.Value)
            .OfType<string>()
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .ToArray();

        var allowedOrigins = configuredOrigins.Length > 0
            ? configuredOrigins
            : builder.Environment.IsDevelopment()
                ? new[] { "http://localhost:5173", "https://localhost:5173" }
                : Array.Empty<string>();

        builder.Services.AddCors(options =>
        {
            options.AddPolicy("Frontend", policy =>
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            });
        });

        // Room state is currently process-local. Use a persistent shared store before
        // scaling the API to multiple instances.
        builder.Services.AddSingleton<RoomStore>();
        builder.Services.AddSingleton(new RuntimeAdmission(!builder.Environment.IsProduction()));
        builder.Services.AddSignalR(options => { options.AddFilter<UnoHubThrottle>(); options.MaximumReceiveMessageSize = 16 * 1024; options.MaximumParallelInvocationsPerClient = 1; options.EnableDetailedErrors = false; });
        builder.Services.AddSingleton<RoomRealtimePublisher>();
        builder.Services.AddSingleton<RuntimeRecoveryService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<RuntimeRecoveryService>());
        builder.Services.AddHostedService<UnoTurnTimeoutService>();
        builder.Services.AddHostedService<BotTurnService>();
        builder.Services.AddHostedService<Uno.Api.Progression.MatchResultWriter>();

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        if (!string.IsNullOrWhiteSpace(connectionString))
            builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));

        builder.Services.AddSingleton<PasswordHasher<AccountIdentity>>();
        var jwtKey = builder.Configuration["Jwt:SigningKey"];
        var authentication = builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme);
        if (!string.IsNullOrWhiteSpace(jwtKey))
        {
            if (System.Text.Encoding.UTF8.GetByteCount(jwtKey) < 32)
                throw new InvalidOperationException("Jwt:SigningKey must contain at least 32 bytes.");
            var jwt = new JwtSettings(jwtKey);
            builder.Services.AddSingleton(jwt);
            authentication.AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (context.HttpContext.Request.Path.StartsWithSegments("/hubs/uno-room") && context.Request.Query.TryGetValue("access_token", out var token)) context.Token = token.ToString();
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        if (!Guid.TryParse(context.Principal?.FindFirst("sid")?.Value,out var sessionId) ||
                            !Guid.TryParse(context.Principal?.FindFirst("sub")?.Value,out var userId) ||
                            context.HttpContext.RequestServices.GetService<NpgsqlDataSource>() is not {} source)
                        { context.Fail("Invalid session."); return; }
                        await using var db = await source.OpenConnectionAsync(context.HttpContext.RequestAborted);
                        var active = await db.ExecuteScalarAsync<bool>(new CommandDefinition(
                            "select exists(select 1 from uno.auth_sessions where id=@SessionId and user_id=@UserId and revoked_at is null and expires_at>now())",
                            new { SessionId=sessionId,UserId=userId },cancellationToken:context.HttpContext.RequestAborted));
                        if (!active) context.Fail("Session expired.");
                    }
                };
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = JwtSettings.Issuer,
                    ValidateAudience = true, ValidAudience = JwtSettings.Audience,
                    ValidateIssuerSigningKey = true, IssuerSigningKey = jwt.SigningKey,
                    ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(15),
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
                };
            });
        }
        else
        {
            authentication.AddJwtBearer(options =>
            {
                options.Events = new JwtBearerEvents { OnMessageReceived = context =>
                {
                    context.NoResult();
                    return Task.CompletedTask;
                }};
            });
        }
        builder.Services.AddAuthorization();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.OnRejected = (context, _) =>
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Uno.RateLimit").LogWarning("Rate limit rejected {Method} {Path}", context.HttpContext.Request.Method, context.HttpContext.Request.Path);
                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext,string>(context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 180, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("rooms", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 40, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("social", context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });

        configureServices?.Invoke(builder.Services);
        var app = builder.Build();

        app.UseForwardedHeaders();
        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        if (app.Environment.IsProduction()) app.UseHsts();
        app.UseHttpsRedirection();
        app.UseWebSockets();
        app.UseCors("Frontend");
        app.Use(async (context, next) =>
        {
            // SignalR invocations have their own admission tickets; do not hold
            // a ticket for the entire lifetime of a WebSocket connection.
            if (context.Request.Path.StartsWithSegments("/api/health") || context.Request.Path.StartsWithSegments("/hubs/uno-room")) { await next(); return; }
            using var ticket = context.RequestServices.GetRequiredService<RuntimeAdmission>().TryEnter();
            if (ticket is null) { context.Response.StatusCode = 503; return; }
            await next();
        });
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            if (!app.Environment.IsDevelopment()) context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
            context.Response.Headers["Cache-Control"] = "no-store";
            if (context.Request.Headers["X-Uno-Browser"] == "1" &&
                !HttpMethods.IsGet(context.Request.Method) &&
                !HttpMethods.IsHead(context.Request.Method) &&
                (!context.Request.Headers.TryGetValue("Origin", out var browserOrigin) ||
                 !(allowedOrigins.Contains(browserOrigin.ToString(), StringComparer.Ordinal) ||
                   browserOrigin.ToString() == $"{context.Request.Scheme}://{context.Request.Host}")))
            {
                context.Response.StatusCode = 403;
                return;
            }
            if (context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && context.User.Identity?.IsAuthenticated != true)
            {
                context.Response.StatusCode = 401;
                return;
            }
            if (context.WebSockets.IsWebSocketRequest && context.Request.Headers.TryGetValue("Origin", out var origin) && !allowedOrigins.Contains(origin.ToString(), StringComparer.Ordinal))
            {
                context.Response.StatusCode = 403;
                return;
            }
            await next();
        });
        app.UseAuthorization();
        if (!browserTestHost || !app.Environment.IsDevelopment()) app.UseRateLimiter();

        app.MapGet("/api/health/database", async (HttpContext context, CancellationToken cancellationToken) =>
        {
            var source = context.RequestServices.GetService<NpgsqlDataSource>();
            if (source is null)
                return Results.Json(new { status = "not_configured" }, statusCode: 503);
            try
            {
                await using var connection = await source.OpenConnectionAsync(cancellationToken);
                await connection.ExecuteScalarAsync<int>(new CommandDefinition("select 1", commandTimeout: 5, cancellationToken: cancellationToken));
                return Results.Json(new { status = "connected" });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Json(new { status = "unavailable" }, statusCode: 503);
            }
        });
        app.MapGet("/api/health/deployment", (RoomStore rooms) =>
        {
            var status = rooms.GetDeploymentStatus();
            return Results.Ok(new { status.Draining, status.ActiveMatches, status.Deadline });
        });
        app.MapPost("/api/health/deployment/{id:guid}", (Guid id, HttpContext context, RoomStore rooms, RuntimeAdmission admission, IConfiguration config) =>
        {
            if (!DeploymentAuthorized(context, config)) return Results.Unauthorized();
            if (!admission.Active) return Results.StatusCode(503);
            try { return Results.Ok(rooms.BeginDeployment(id, Math.Clamp(config.GetValue("Deployment:MatchDrainTimeoutMinutes", 30), 0, 30))); }
            catch (InvalidOperationException) { return Results.Conflict(); }
        });
        app.MapDelete("/api/health/deployment/{id:guid}", (Guid id, HttpContext context, RoomStore rooms, IConfiguration config) =>
        {
            if (!DeploymentAuthorized(context, config)) return Results.Unauthorized();
            rooms.CancelDeployment(id);
            return Results.NoContent();
        });
        app.MapGet("/api/health/version", () => Results.Ok(new { commit = Environment.GetEnvironmentVariable("RENDER_GIT_COMMIT") ?? "unknown" }));
        app.MapGet("/api/health/live", () => Results.Ok());
        app.MapGet("/api/health/ready", (RuntimeRecoveryService recovery) =>
            recovery.Healthy ? Results.Ok() : Results.StatusCode(503));
        app.MapControllers();
        app.MapHub<UnoRoomHub>("/hubs/uno-room", options => options.CloseOnAuthenticationExpiration = true);

        return app;
    }
}
