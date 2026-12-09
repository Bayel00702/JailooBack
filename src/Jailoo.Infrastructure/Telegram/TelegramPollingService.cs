using System.Text.Json;
using Jailoo.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Telegram;

/// <summary>
/// Для локальной разработки: бот сам спрашивает Telegram о новых сообщениях (getUpdates), публичный адрес не нужен.
/// Включается только настройкой Telegram:Polling = true. В продакшене используется вебхук.
/// </summary>
public class TelegramPollingService(
    TelegramSettings settings, ITelegramClient client, IServiceScopeFactory scopes, ILogger<TelegramPollingService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!settings.Polling || !client.IsConfigured) return;

        try
        {
            await client.DeleteWebhookAsync(stop); // polling и вебхук одновременно не работают
            log.LogInformation("Telegram: режим polling включён");
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { log.LogWarning("Telegram polling: не удалось сбросить вебхук: {Message}", ex.Message); }

        long offset = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var json = await client.GetUpdatesAsync(offset, 25, stop);
                using var doc = JsonDocument.Parse(json);
                foreach (var update in doc.RootElement.EnumerateArray())
                {
                    offset = update.GetProperty("update_id").GetInt64() + 1;
                    using var scope = scopes.CreateScope();
                    var handler = scope.ServiceProvider.GetRequiredService<TelegramUpdateHandler>();
                    try { await handler.HandleAsync(update.GetRawText(), stop); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        log.LogError(ex, "Telegram: не удалось обработать обновление");
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                log.LogWarning("Telegram polling: {Message}", ex.Message);
                try { await Task.Delay(TimeSpan.FromSeconds(5), stop); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
