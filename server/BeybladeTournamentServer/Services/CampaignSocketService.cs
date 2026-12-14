using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using BeybladeTournamentServer.Models;
using Microsoft.Extensions.Logging;

namespace BeybladeTournamentServer.Services;

public class CampaignSocketService : IDisposable
{
    private readonly ILogger<CampaignSocketService> _logger;
    private readonly ConcurrentDictionary<WebSocket, string> _socketToCampaignId = new();

    private CancellationTokenSource? _broadcastCts;
    private Task? _broadcastTask;
    private volatile Match? _currentCampaign;

    public CampaignSocketService(ILogger<CampaignSocketService> logger)
    {
        _logger = logger;
    }

    public Task AddSocketAsync(WebSocketContext context, string campaignId)
    {
        var webSocket = context.WebSocket;

        if (webSocket.State == WebSocketState.Open)
        {
            if (_socketToCampaignId.TryAdd(webSocket, campaignId))
            {
                _logger.LogInformation(
                    "Campaign socket added: {Count}",
                    _socketToCampaignId.Count);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveSocketAsync(WebSocket webSocket)
    {
        if (_socketToCampaignId.TryRemove(webSocket, out _))
        {
            _logger.LogInformation(
                "Campaign socket removed: {Count}",
                _socketToCampaignId.Count);
        }

        return Task.CompletedTask;
    }

    public void SetCurrentCampaign(Match campaign)
    {
        _currentCampaign = campaign;

        _logger.LogInformation(
            "Campaign set: {MatchId}",
            campaign.MatchId);
    }

    public Match? GetCurrentCampaign() => _currentCampaign;

    public Task StartBroadcastTimerAsync(
        TimeSpan interval,
        Func<Match?, bool> shouldContinue)
    {
        if (_broadcastTask != null && !_broadcastTask.IsCompleted)
        {
            return Task.CompletedTask;
        }

        _broadcastCts?.Dispose();
        _broadcastCts = new CancellationTokenSource();

        _broadcastTask = RunBroadcastLoopAsync(
            interval,
            shouldContinue,
            _broadcastCts.Token);

        return Task.CompletedTask;
    }

    private async Task RunBroadcastLoopAsync(
        TimeSpan interval,
        Func<Match?, bool> shouldContinue,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(interval);

            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                var campaign = _currentCampaign;

                if (campaign == null || !shouldContinue(campaign))
                {
                    continue;
                }

                await BroadcastAsync();
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Campaign broadcast timer stopped.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Campaign broadcast timer failed.");
        }
    }

    public async Task StopBroadcastTimerAsync()
    {
        if (_broadcastCts == null)
        {
            return;
        }

        await _broadcastCts.CancelAsync();

        if (_broadcastTask != null)
        {
            await _broadcastTask;
        }

        _broadcastCts.Dispose();
        _broadcastCts = null;
        _broadcastTask = null;
    }

    private async Task BroadcastAsync()
    {
        var campaign = _currentCampaign;

        if (campaign == null)
        {
            return;
        }

        var json = System.Text.Json.JsonSerializer.Serialize(
            new
            {
                type = "campaign.update",
                campaignId = campaign.MatchId,
                title = campaign.Title,
                status = campaign.Status.ToString().ToLowerInvariant(),
                options = campaign.Options.Select(o => new
                {
                    name = o.Name,
                    total = GetOptionTotal(o.Name)
                })
            });

        await SendToAllAsync(json);
    }

    private int GetOptionTotal(string optionName)
    {
        // Placeholder until integrated with tournament/score service.
        return 0;
    }

    private async Task SendToAllAsync(string message)
    {
        var buffer = Encoding.UTF8.GetBytes(message);

        foreach (var webSocket in _socketToCampaignId.Keys.ToArray())
        {
            if (webSocket.State != WebSocketState.Open)
            {
                continue;
            }

            try
            {
                await webSocket.SendAsync(
                    new ArraySegment<byte>(buffer),
                    WebSocketMessageType.Text,
                    endOfMessage: true,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send message to socket");
                _socketToCampaignId.TryRemove(webSocket, out _);
            }
        }
    }

    public void Dispose()
    {
        _broadcastCts?.Cancel();
        _broadcastCts?.Dispose();

        _broadcastCts = null;
        _broadcastTask = null;

        _socketToCampaignId.Clear();
    }
}