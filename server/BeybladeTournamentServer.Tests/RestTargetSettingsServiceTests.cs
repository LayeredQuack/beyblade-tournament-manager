using BeybladeTournamentServer.Integration;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace BeybladeTournamentServer.Tests;

public sealed class RestTargetSettingsServiceTests
{
    [Fact]
    public void DefaultsToLocalhostPort9001WhenNoConfigurationIsProvided()
    {
        var configuration = new ConfigurationBuilder().Build();
        var service = new RestTargetSettingsService(configuration);

        Assert.Equal(new RestTargetSettings("localhost", 9001), service.Current);
    }

    [Fact]
    public void ReadsRestTargetFromAppSettingsConfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RestTarget:Ip"] = "192.168.1.40",
                ["RestTarget:Port"] = "9010"
            })
            .Build();

        var service = new RestTargetSettingsService(configuration);

        Assert.Equal(new RestTargetSettings("192.168.1.40", 9010), service.Current);
    }

    [Fact]
    public void RuntimeUpdateOverridesTheConfiguredTarget()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RestTarget:Ip"] = "localhost",
                ["RestTarget:Port"] = "9001"
            })
            .Build();
        var service = new RestTargetSettingsService(configuration);

        var updated = service.Update("10.0.0.15", 9100);

        Assert.Equal(new RestTargetSettings("10.0.0.15", 9100), updated);
        Assert.Equal(updated, service.Current);
    }
}
