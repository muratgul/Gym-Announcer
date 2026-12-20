using System.Net.Http;
using System.Text;
using System.Text.Json;
using GymAnnouncer.Core.Interfaces;
using GymAnnouncer.Core.Models;
using Microsoft.Extensions.Logging;

namespace GymAnnouncer.Infrastructure.Platform;

public sealed class ExternalNotificationService : IExternalNotificationService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly ILogger<ExternalNotificationService> _logger;

    public ExternalNotificationService(ILogger<ExternalNotificationService> logger)
    {
        _logger = logger;
    }

    public async Task SendAlertAsync(NotificationConfig config, string title, string message, CancellationToken cancellationToken = default)
    {
        if (config == null) return;
        var fullText = $"🔔 *{title}*\n{message}";

        if (!string.IsNullOrWhiteSpace(config.TelegramBotToken) && !string.IsNullOrWhiteSpace(config.TelegramChatId))
        {
            try
            {
                var url = $"https://api.telegram.org/bot{config.TelegramBotToken.Trim()}/sendMessage";
                var payload = JsonSerializer.Serialize(new
                {
                    chat_id = config.TelegramChatId.Trim(),
                    text = fullText,
                    parse_mode = "Markdown"
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                await Http.PostAsync(url, content, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send Telegram alert.");
            }
        }

        if (!string.IsNullOrWhiteSpace(config.DiscordWebhookUrl))
        {
            try
            {
                var payload = JsonSerializer.Serialize(new
                {
                    content = $"**{title}**\n{message}"
                });
                using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                await Http.PostAsync(config.DiscordWebhookUrl.Trim(), content, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send Discord alert.");
            }
        }
    }
}
