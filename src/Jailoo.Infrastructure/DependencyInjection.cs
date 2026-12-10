using Jailoo.Application.Auth;
using Jailoo.Application.Bookings;
using Jailoo.Application.Catalog;
using Jailoo.Application.Notifications;
using Jailoo.Application.Payments;
using Jailoo.Application.Photos;
using Jailoo.Domain.Enums;
using Jailoo.Infrastructure.Identity;
using Jailoo.Infrastructure.Jobs;
using Jailoo.Infrastructure.Notifications;
using Jailoo.Infrastructure.Payments;
using Jailoo.Infrastructure.Persistence;
using Jailoo.Infrastructure.Photos;
using Jailoo.Infrastructure.Services;
using Jailoo.Infrastructure.Telegram;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jailoo.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString("Default")
                 ?? throw new InvalidOperationException(
                     "ConnectionStrings:Default не задана. Для разработки: dotnet user-secrets set \"ConnectionStrings:Default\" \"...\"");

        services.AddDbContext<AppDbContext>(o => o
            .UseNpgsql(cs, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention());

        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = false;
                o.SignIn.RequireConfirmedPhoneNumber = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        // Настройки
        var mode = (config["PAYMENT_MODE"] ?? config["Payment:Mode"])?.Trim().ToLowerInvariant() == "full"
            ? PaymentMode.Full : PaymentMode.Deposit;
        services.AddSingleton(new PaymentSettings(mode));
        services.AddSingleton(JwtOptions.FromConfiguration(config));
        services.AddSingleton<TokenService>();

        // Каталог и расчёты
        services.AddScoped<ICatalogService, CatalogService>();
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        services.AddScoped<QuoteService>();
        services.AddScoped<IQuoteService>(sp => sp.GetRequiredService<QuoteService>());

        // Авторизация и бронь
        var smsProvider = (config["Sms:Provider"] ?? "mock").Trim().ToLowerInvariant();
        if (smsProvider != "mock")
            throw new InvalidOperationException($"SMS-провайдер '{smsProvider}' пока не реализован. Используйте Sms:Provider = mock.");
        services.AddScoped<ISmsSender, MockSmsSender>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<BookingService>();
        services.AddScoped<IBookingService>(sp => sp.GetRequiredService<BookingService>());
        services.AddScoped<IVoucherService, VoucherService>();

        // Оплата: шлюз за интерфейсом (сейчас только мок; реальный подключим после регистрации ОсОО/ИП)
        var providerName = (config["Payments:Provider"] ?? "mock").Trim().ToLowerInvariant();
        if (providerName != "mock")
            throw new InvalidOperationException($"Платёжный провайдер '{providerName}' пока не реализован. Используйте Payments:Provider = mock.");
        services.AddSingleton(new MockPaymentProvider(config["Payments:Mock:Secret"] ?? "dev-mock-secret-change-me"));
        services.AddSingleton<IPaymentProvider>(sp => sp.GetRequiredService<MockPaymentProvider>());
        services.AddScoped<PaymentService>();

        // Уведомления: Telegram-бот для партнёров и письма туристам. Без токена/ключа работают в режиме «в консоль».
        services.AddSingleton(new TelegramSettings
        {
            BotToken = config["Telegram:BotToken"],
            BotUsername = config["Telegram:BotUsername"],
            WebhookSecret = config["Telegram:WebhookSecret"],
            AdminChatId = long.TryParse(config["Telegram:AdminChatId"], out var adminChat) ? adminChat : null,
            Polling = bool.TryParse(config["Telegram:Polling"], out var polling) && polling,
        });
        services.AddSingleton<ITelegramClient, TelegramClient>();
        services.AddSingleton(new EmailSettings
        {
            ApiKey = config["Email:ResendApiKey"],
            From = config["Email:From"] ?? "Жайлоо <onboarding@resend.dev>",
        });
        services.AddSingleton<IEmailSender, ResendEmailSender>();
        services.AddScoped<PartnerBookingService>();
        services.AddScoped<TelegramLinkService>();
        services.AddScoped<TelegramUpdateHandler>();
        services.AddScoped<NotificationService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<PartnerCabinetService>();
        services.AddScoped<AdminCatalogService>();
        services.AddScoped<AdminOpsService>();
        services.AddScoped<ReviewService>();

        // Фото: Cloudinary. CloudName в appsettings, ApiKey и ApiSecret только в User Secrets или переменных окружения.
        services.AddSingleton(new CloudinarySettings
        {
            CloudName = config["Cloudinary:CloudName"],
            ApiKey = config["Cloudinary:ApiKey"],
            ApiSecret = config["Cloudinary:ApiSecret"],
        });
        services.AddSingleton<ICloudinaryClient, CloudinaryClient>();
        services.AddScoped<PhotoService>();
        services.AddHostedService<TelegramPollingService>();

        services.AddHostedService<BackgroundJobsService>();
        return services;
    }
}
