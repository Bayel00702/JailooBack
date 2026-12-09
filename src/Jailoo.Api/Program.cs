using System.Text;
using System.Threading.RateLimiting;
using Jailoo.Api;
using Jailoo.Application;
using Jailoo.Infrastructure;
using Jailoo.Infrastructure.Identity;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Seed;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Swashbuckle.AspNetCore.SwaggerUI;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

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
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "sub",
                RoleClaimType = "role",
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

    app.UseSerilogRequestLogging();
    app.UseExceptionHandler();
    app.UseCors();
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