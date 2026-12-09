using Jailoo.Infrastructure.Notifications;
using Jailoo.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Jobs;

/// <summary>
/// Фоновые задачи (пока без Hangfire): раз в минуту — истечение удержаний и уведомления (Telegram, email);
/// раз в 10 минут — сверка платежей; раз в 15 минут — автостатус completed. Все операции идемпотентны.
/// </summary>
public class BackgroundJobsService(IServiceScopeFactory scopes, ILogger<BackgroundJobsService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        var tick = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                tick++;
                await RunAsync(reconcile: tick % 10 == 0, complete: tick % 15 == 0, stoppingToken);
            }
        }
        catch (OperationCanceledException) { /* остановка приложения */ }
    }

    private async Task RunAsync(bool reconcile, bool complete, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var bookings = scope.ServiceProvider.GetRequiredService<BookingService>();

            var expired = await bookings.ExpireOverdueAsync(ct);
            if (expired > 0) log.LogInformation("Истекло удержаний: {Count}", expired);

            if (reconcile)
            {
                var payments = scope.ServiceProvider.GetRequiredService<PaymentService>();
                var n = await payments.ReconcileAsync(ct);
                if (n > 0) log.LogInformation("Сверка платежей: обработано {Count}", n);
            }
            if (complete)
            {
                var n = await bookings.CompleteFinishedAsync(ct);
                if (n > 0) log.LogInformation("Завершено броней: {Count}", n);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Ошибка фоновой задачи");
        }

        // Уведомления отдельно: их сбой не должен мешать истечению удержаний и сверке.
        try
        {
            using var scope = scopes.CreateScope();
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            var sent = await notifications.RunAsync(ct);
            if (sent > 0) log.LogInformation("Отправлено уведомлений: {Count}", sent);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Ошибка отправки уведомлений");
        }
    }
}
