using System.Text.Json;
using BeybladeTournamentServer.Access;
using BeybladeTournamentServer.Hosting;
using BeybladeTournamentServer.Realtime;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace BeybladeTournamentServer.Tests;

/// <summary>The real server wiring on a throwaway database, spoken to with socket messages but without a network.</summary>
internal sealed class EventHarness : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private EventHarness(string directory, ServiceProvider services)
    {
        Directory = directory;
        _services = services;
    }

    public string Directory { get; }

    public T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    public static async Task<EventHarness> StartAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "beyblade-tests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:TournamentDb"] = $"Data Source={Path.Combine(directory, "tournament.db")}"
            })
            .Build();
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IWebHostEnvironment>(new TestEnvironment { ContentRootPath = directory, WebRootPath = directory })
            .AddTournamentServices()
            .BuildServiceProvider();
        await services.GetRequiredService<SavedDataPreparation>().PrepareAsync();
        return new EventHarness(directory, services);
    }

    public TestClient Connect(bool onHostComputer = false, string address = "192.168.1.20")
    {
        var socket = new RecordingWebSocket();
        var id = Get<WebSocketConnectionManager>().Register(socket);
        return new TestClient(Get<SocketMessageRouter>(), socket, new ClientSession(id, address, onHostComputer));
    }

    public async Task<TestClient> ConnectOperatorAsync(string pin = "2468", string? name = null)
    {
        var client = Connect(onHostComputer: true);
        await client.OkAsync(SocketMessageTypes.SetOperatorPin, new { pin, name });
        return client;
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = "";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "Tests";
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = await Get<TournamentDbAccess>().OpenConnectionAsync();
        await using var command = new SqliteCommand(sql, connection);
        return (T)Convert.ChangeType((await command.ExecuteScalarAsync())!, typeof(T));
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = await Get<TournamentDbAccess>().OpenConnectionAsync();
        await using var command = new SqliteCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        System.IO.Directory.Delete(Directory, recursive: true);
    }
}

internal sealed class TestClient(SocketMessageRouter router, RecordingWebSocket socket, ClientSession session)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ClientSession Session { get; } = session;

    public IReadOnlyList<JsonElement> Received =>
        socket.Messages.Select(message => JsonDocument.Parse(message).RootElement).ToList();

    public async Task<JsonElement> SendAsync(string type, object payload)
    {
        var requestId = Guid.NewGuid();
        await router.RouteAsync(
            Session,
            JsonSerializer.Serialize(new { type, requestId, payload }, Json),
            CancellationToken.None,
            CancellationToken.None);
        return Received.Single(message =>
            message.GetProperty("requestId").ValueKind == JsonValueKind.String &&
            message.GetProperty("requestId").GetGuid() == requestId);
    }

    public async Task<JsonElement> OkAsync(string type, object payload)
    {
        var reply = await SendAsync(type, payload);
        Assert.True(reply.GetProperty("type").GetString() != "error", $"{type}: {reply}");
        return reply.GetProperty("payload");
    }

    public async Task<T> OkAsync<T>(string type, object payload) => (await OkAsync(type, payload)).Deserialize<T>(Json)!;

    /// <summary>Returns the error's code and message.</summary>
    public async Task<(string Code, string Message)> FailsAsync(string type, object payload)
    {
        var reply = await SendAsync(type, payload);
        Assert.Equal("error", reply.GetProperty("type").GetString());
        var error = reply.GetProperty("payload");
        return (error.GetProperty("code").GetString()!, error.GetProperty("message").GetString()!);
    }

    public async Task<TournamentSnapshot> StartAsync(
        int players = 4, int swissRounds = 2, int topCut = 2, bool thirdPlace = false, int stadiums = 1)
    {
        var created = await OkAsync<CreatedTournamentResult>(
            SocketMessageTypes.StartTournament,
            new StartTournamentRequestPayload(
                "Cup",
                swissRounds,
                topCut,
                Enumerable.Range(1, players)
                    .Select(i => new TournamentSetupPlayer($"p{i}", $"Blader {i}"))
                    .ToList(),
                thirdPlace,
                stadiums));
        return await StateAsync(created.TournamentId);
    }

    public async Task<TournamentSnapshot> StateAsync(long tournamentId) =>
        (await OkAsync<TournamentStateResponsePayload>(SocketMessageTypes.GetTournament, new { tournamentId })).Tournament;

    public async Task<TournamentSnapshot> ScoreAsync(TournamentSnapshot state, TournamentMatch match, int one, int two) =>
        (await OkAsync<TournamentStateResponsePayload>(
            SocketMessageTypes.RecordMatchResult,
            new RecordMatchResultRequestPayload(state.Tournament.Id, match.Id, one, two))).Tournament;

    /// <summary>Player 1 wins every match until the event is over, or until <paramref name="stop"/> says so.</summary>
    public async Task<TournamentSnapshot> PlayAsync(TournamentSnapshot state, Func<TournamentSnapshot, bool>? stop = null)
    {
        while (stop?.Invoke(state) != true &&
               state.Matches.FirstOrDefault(match => !match.IsCompleted) is { } open)
        {
            state = await ScoreAsync(state, open, 4, 1);
        }

        return state;
    }

    public async Task<IReadOnlyList<TournamentChangeEntry>> ChangesAsync(long tournamentId) =>
        (await OkAsync<TournamentChangesLoadedResponsePayload>(
            SocketMessageTypes.GetTournamentChanges, new { tournamentId })).Changes;

    public async Task<TournamentSnapshot> UndoNewestAsync(long tournamentId)
    {
        var changeId = (await ChangesAsync(tournamentId)).First(change => change.CanUndo).Id;
        return (await OkAsync<TournamentStateResponsePayload>(
            SocketMessageTypes.UndoTournamentChange, new { tournamentId, changeId })).Tournament;
    }

    public async Task<IReadOnlyList<BackupInfo>> BackupsAsync() =>
        (await OkAsync<BackupsLoadedResponsePayload>(SocketMessageTypes.GetBackups, new { })).Backups;
}
