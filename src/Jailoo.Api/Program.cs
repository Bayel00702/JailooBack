using System.Text;
using System.Threading.RateLimiting;
using Jailoo.Api;
using Jailoo.Application;
using Jailoo.Application.Security;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure;
using Jailoo.Infrastructure.Identity;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Seed;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Swashbuckle.AspNetCore.SwaggerUI;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Безопасность при старте: вне разработки не запускаемся с заглушками и слабыми секретами.
    var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
    var security = StartupSecurity.Evaluate(new StartupSecurityInput(
        builder.Environment.IsDevelopment(),
        builder.Configuration["Payments:Provider"], builder.Configuration["Payments:Mock:Secret"],
        builder.Configuration["Sms:Provider"], builder.Configuration.GetValue<bool>("Security:AllowMockProviders"),
        builder.Configuration["Telegram:BotToken"], builder.Configuration["Telegram:WebhookSecret"],
        builder.Configuration.GetValue<bool>("Telegram:Polling"),
        builder.Configuration["AllowedHosts"], corsOrigins));
    if (security.Errors.Count > 0)
        throw new InvalidOperationException("Небезопасные настройки:\n - " + string.Join("\n - ", security.Errors));
    foreach (var w in security.Warnings) Log.Warning("Безопасность: {Warning}", w);

    var adminIps = AdminIpPolicy.Parse(builder.Configuration["Security:AdminAllowedIps"]);
    var behindProxy = builder.Configuration.GetValue<bool>("Security:BehindProxy");
    var swaggerEnabled = builder.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("Swagger:Enabled");

    // Ограничение размера тела запроса: 1 МБ (вебхуки и JSON API больше не нужны).
    builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 1_048_576);

    // За прокси (Render, Nginx) настоящий IP клиента приходит в X-Forwarded-For. Включать только если API доступен лишь через прокси.
    if (behindProxy)
    {
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
#pragma warning disable ASPDEPR005
            o.KnownNetworks.Clear();
#pragma warning restore ASPDEPR005
            o.KnownProxies.Clear();
        });
    }

    builder.Host.UseSerilog((ctx, cfg) => cfg
        .ReadFrom.Configuration(ctx.Configuration)
        .Enrich.FromLogContext()
        .WriteTo.Console());

    builder.Services.AddApplication();
    builder.Services.AddInfrastructure(builder.Configuration);

    // JWT: access-токен проверяется здесь, выпускается в TokenService.
    var jwt = JwtOptions.FromConfiguration(builder.Configuration);
    builder.Services
        .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
        .AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = jwt.Issuer,
                ValidateAudience = true, ValidAudience = jwt.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "sub",
                RoleClaimType = "role",
            };
            // Заблокированный хозяин теряет доступ сразу, а не когда истечёт access-токен.
            o.Events = new JwtBearerEvents
            {
                OnTokenValidated = async ctx =>
                {
                    if (ctx.Principal?.IsInRole(Roles.Partner) != true) return;
                    if (!Guid.TryParse(ctx.Principal.FindFirst("sub")?.Value, out var userId)) return;
                    var db = ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                    var blocked = await db.Partners.AsNoTracking()
                        .AnyAsync(p => p.ProfileId == userId && p.Status == PartnerStatus.Blocked, ctx.HttpContext.RequestAborted);
                    if (blocked) ctx.Fail("partner_blocked");
                },
            };
        });
    builder.Services.AddAuthorization();

    builder.Services.AddControllers();
    builder.Services.AddExceptionHandler<ApiExceptionHandler>();
    builder.Services.AddProblemDetails();
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();

    // Rate limiting (ТЗ, раздел 12): авторизация, /cart/quote, /bookings.
    builder.Services.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        static string Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "anon";

        // Общий лимит на IP. Вебхуки Telegram и платёжной системы и /health не ограничиваем: их защищает подпись.
        o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        {
            var path = http.Request.Path;
            if (path.StartsWithSegments("/health") || path.StartsWithSegments("/api/v1/telegram/webhook")
                || path.StartsWithSegments("/api/v1/payments/webhook"))
                return RateLimitPartition.GetNoLimiter("exempt");
            return RateLimitPartition.GetFixedWindowLimiter(Ip(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 240, Window = TimeSpan.FromMinutes(1) });
        });

        o.AddPolicy("quote", h => RateLimitPartition.GetFixedWindowLimiter(Ip(h),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
        o.AddPolicy("auth", h => RateLimitPartition.GetFixedWindowLimiter(Ip(h),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        o.AddPolicy("bookings", h => RateLimitPartition.GetFixedWindowLimiter(
            h.User.FindFirst("sub")?.Value ?? Ip(h),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    });

    // CORS для фронтенда. Адреса берутся из appsettings: "Cors": { "Origins": [ "https://ваш-домен" ] }
    builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
        .WithOrigins(
            builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
            ?? ["http://localhost:5173", "http://localhost:3000"])
        .AllowAnyHeader()
        .AllowAnyMethod()));

    var app = builder.Build();

    if (behindProxy) app.UseForwardedHeaders();
    if (!app.Environment.IsDevelopment()) app.UseHsts();

    app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "geolocation=(), camera=(), microphone=()";
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            h["Cache-Control"] = "no-store";
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        }
        await next();
    });

    // Админка только с разрешённых IP (если список задан). Чужим отвечаем 404, будто такого пути нет.
    if (adminIps.Count > 0)
    {
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/api/v1/admin")
                && !AdminIpPolicy.Allows(ctx.Connection.RemoteIpAddress?.ToString(), adminIps))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next();
        });
    }

    app.UseSerilogRequestLogging();
    app.UseExceptionHandler();
    app.UseCors();
    if (swaggerEnabled)
    {
        app.UseSwagger();
        app.UseSwaggerUI(o =>
        {
            // Окошко «JWT» в правом верхнем углу Swagger: вставьте accessToken, и он добавится ко всем запросам.
            o.UseRequestInterceptor(
                "(req) => { var t = localStorage.getItem('jailooToken'); if (t) { req.headers['Authorization'] = 'Bearer ' + t; } return req; }");
            o.HeadContent = """
                <script>
                window.addEventListener('DOMContentLoaded', function () {
                  var box = document.createElement('div');
                  box.style.cssText = 'position:fixed;top:8px;right:8px;z-index:99999;background:#fff;color:#000;padding:6px 8px;border:1px solid #888;border-radius:4px;font:12px sans-serif';
                  box.innerHTML = 'JWT: <input id="jailooTok" size="28"> <button id="jailooTokBtn">OK</button> <span id="jailooTokMsg"></span>';
                  document.body.appendChild(box);
                  var input = document.getElementById('jailooTok');
                  input.value = localStorage.getItem('jailooToken') || '';
                  document.getElementById('jailooTokBtn').onclick = function () {
                    localStorage.setItem('jailooToken', input.value.trim());
                    document.getElementById('jailooTokMsg').textContent = 'сохранён';
                  };
                });
                </script>
                """;
        });
    }
    app.UseHttpsRedirection();
    app.UseAuthentication();
    app.UseRateLimiter();
    app.UseAuthorization();
    app.MapControllers();

    app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
        Results.Ok(new { status = "ok", db = await db.Database.CanConnectAsync(ct) }));

    using (var scope = app.Services.CreateScope())
    {
        // В разработке: применяем миграции и засеиваем демо-данные.
        if (app.Environment.IsDevelopment())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
            await DemoDataSeeder.SeedAsync(scope.ServiceProvider);
        }
        await IdentitySeeder.EnsureRolesAsync(scope.ServiceProvider);
        await IdentitySeeder.EnsureAdminAsync(scope.ServiceProvider, app.Configuration["Bootstrap:AdminPhone"]);
    }

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "API не запустился");
}
finally
{
    Log.CloseAndFlush();
}
