using System.Text.Json;
using BeybladeTournamentServer.Data;
using BeybladeTournamentServer.Services;
using BeybladeTournamentServer.SocketMessage;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class BackupTests
{
    [Fact]
    public async Task EventIsBackedUpAtTheStartOfEveryRoundAndAtTheEnd()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();

        await client.PlayAsync(await client.StartAsync(players: 4, swissRounds: 2, topCut: 4));

        Assert.Equal(
            ["Cup finished", "Cup top cut round 2", "Cup top cut round 1", "Cup Swiss round 2", "Cup Swiss round 1"],
            (await client.BackupsAsync()).Select(backup => backup.Label));
        // One self-contained file each, with no half-written ones left over.
        Assert.All(
            Directory.GetFiles(harness.Get<SavedDataLocation>().BackupFolder), file => Assert.EndsWith(".db", file));
    }

    [Fact]
    public async Task Restore_BringsBackTheOldState_SavesTheCurrentOne_AndTellsEveryScreen()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var player = harness.Connect();
        var start = await client.StartAsync();
        var roundTwo = await client.PlayAsync(start, state => state.Tournament.CurrentRound == 2);
        var backup = (await client.BackupsAsync())[0];
        var finished = await client.PlayAsync(roundTwo);

        await client.OkAsync(SocketMessageTypes.RestoreBackup, new { fileName = backup.FileName });

        Assert.Equal(
            JsonSerializer.Serialize(roundTwo), JsonSerializer.Serialize(await client.StateAsync(start.Tournament.Id)));
        Assert.Contains(player.Received, message => message.GetProperty("type").GetString() == SocketMessageTypes.DataRestored);

        // Restoring was a mistake: go forward again, then keep playing.
        var safety = (await client.BackupsAsync()).First(item => item.Label == "Before restoring");
        await client.OkAsync(SocketMessageTypes.RestoreBackup, new { fileName = safety.FileName });
        Assert.Equal(
            JsonSerializer.Serialize(finished), JsonSerializer.Serialize(await client.StateAsync(start.Tournament.Id)));
        await client.PlayAsync(await client.StartAsync(players: 3));
        Assert.Equal("ok", await harness.ScalarAsync<string>("PRAGMA integrity_check;"));
    }

    [Theory]
    [InlineData("../tournament.db")]
    [InlineData("missing.db")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Restore_OnlyAcceptsFilesFromTheList(string? fileName)
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        await client.StartAsync();

        Assert.Equal("NOT_FOUND", (await client.FailsAsync(SocketMessageTypes.RestoreBackup, new { fileName })).Code);
        Assert.Null(harness.Get<BackupService>().FindFile(fileName ?? ""));
    }

    [Fact]
    public async Task Restore_RefusesADamagedFile_AndKeepsTheCurrentData()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        var state = await client.StartAsync();
        var folder = harness.Get<SavedDataLocation>().BackupFolder;
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.db"), "this is not a database, just some text");
        await File.WriteAllBytesAsync(Path.Combine(folder, "empty.db"), []);
        var good = await File.ReadAllBytesAsync(Path.Combine(folder, (await client.BackupsAsync()).Last().FileName));
        await File.WriteAllBytesAsync(Path.Combine(folder, "half.db"), good[..(good.Length / 2)]);

        foreach (var fileName in new[] { "notes.db", "empty.db", "half.db" })
        {
            var error = await client.FailsAsync(SocketMessageTypes.RestoreBackup, new { fileName });
            Assert.Equal("INVALID_STATE", error.Code);
        }

        Assert.Equal(JsonSerializer.Serialize(state), JsonSerializer.Serialize(await client.StateAsync(state.Tournament.Id)));
    }

    [Fact]
    public async Task OldBackupsAreCleanedUp_ButFilesPutThereByHandStay()
    {
        await using var harness = await EventHarness.StartAsync();
        var backups = harness.Get<BackupService>();
        await backups.CreateAsync("first");
        var folder = harness.Get<SavedDataLocation>().BackupFolder;
        await File.WriteAllTextAsync(Path.Combine(folder, "mine.db"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(folder, "mine.db"), DateTime.UnixEpoch);

        for (var i = 0; i < 61; i++) await backups.CreateAsync("later");

        var names = backups.List().Backups.Select(backup => backup.Label).ToList();
        Assert.Equal(61, names.Count);
        Assert.Contains("mine", names);
        Assert.DoesNotContain("first", names);
    }

    [Fact]
    public async Task FailingBackup_DoesNotLoseTheResult()
    {
        await using var harness = await EventHarness.StartAsync();
        var client = await harness.ConnectOperatorAsync();
        await File.WriteAllTextAsync(harness.Get<SavedDataLocation>().BackupFolder, "a file where the folder should be");

        var finished = await client.PlayAsync(await client.StartAsync());

        Assert.Equal(TournamentStatusValues.Completed, finished.Tournament.Status);
    }
}
