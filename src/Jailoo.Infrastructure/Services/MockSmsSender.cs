using Jailoo.Application.Auth;
using Microsoft.Extensions.Logging;

namespace Jailoo.Infrastructure.Services;

/// <summary>Мок SMS: пишет текст в лог. Реальный провайдер подключаем на этапе 6.</summary>
public class MockSmsSender(ILogger<MockSmsSender> log) : ISmsSender
{
    public Task SendAsync(string phone, string text, CancellationToken ct)
    {
        log.LogWarning("[MOCK SMS] {Phone}: {Text}", phone, text);
        return Task.CompletedTask;
    }
}
