using System.Net.Http.Headers;
using System.Text;

namespace BeybladeTournamentServer.Integration;

/// <summary>Retries queued QuackStudio REST notifications until the remote server accepts them.</summary>
public sealed class RestNotificationDispatcher : BackgroundService
{
    private readonly TournamentRestOutboxService _outbox;
    private readonly RestTargetSettingsService _target;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<RestNotificationDispatcher> _logger;

    public RestNotificationDispatcher(
        TournamentRestOutboxService outbox,
        RestTargetSettingsService target,
        IHttpClientFactory httpClientFactory,
        ILogger<RestNotificationDispatcher> logger)
    {
        _outbox = outbox;
        _target = target;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var pending = await _outbox.GetPendingAsync(10, stoppingToken);
                if (pending.Count == 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                    continue;
                }

                foreach (var notification in pending)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    try
                    {
                        using var request = new HttpRequestMessage(
                            HttpMethod.Post,
                            _target.BuildUri(notification.EndpointPath));
                        request.Content = new StringContent(
                            notification.PayloadJson,
                            Encoding.UTF8,
                            "application/json");
                        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                        var client = _httpClientFactory.CreateClient("TournamentManagerRest");
                        using var response = await client.SendAsync(request, stoppingToken);
                        if (response.IsSuccessStatusCode)
                        {
                            await _outbox.MarkDeliveredAsync(notification.Id, stoppingToken);
                            _logger.LogInformation(
                                "Delivered REST notification {NotificationId} to {Endpoint}.",
                                notification.Id, notification.EndpointPath);
                        }
                        else
                        {
                            var body = await response.Content.ReadAsStringAsync(stoppingToken);
                            var error = $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}: {body}";
                            await _outbox.MarkFailedAsync(notification, error, stoppingToken);
                            _logger.LogWarning(
                                "REST notification {NotificationId} failed: {Error}", notification.Id, error);
                        }
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        await _outbox.MarkFailedAsync(notification, ex.Message, stoppingToken);
                        _logger.LogWarning(ex, "REST notification {NotificationId} could not be delivered.", notification.Id);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "REST notification dispatcher iteration failed.");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }
}
