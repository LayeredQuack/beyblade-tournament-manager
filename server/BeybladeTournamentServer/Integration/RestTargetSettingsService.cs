namespace BeybladeTournamentServer.Integration;

public sealed record RestTargetSettings(string Ip, int Port);

/// <summary>Runtime REST destination supplied by the browser's Settings modal.</summary>
public sealed class RestTargetSettingsService
{
    private readonly object _sync = new();
    private RestTargetSettings _current;

    public RestTargetSettingsService(IConfiguration configuration)
    {
        var ip = configuration["RestTarget:Ip"] ?? "localhost";
        var port = configuration.GetValue<int?>("RestTarget:Port") ?? 9001;
        _current = Validate(ip, port);
    }

    public RestTargetSettings Current
    {
        get { lock (_sync) return _current; }
    }

    public RestTargetSettings Update(string ip, int port)
    {
        var validated = Validate(ip, port);
        lock (_sync) _current = validated;
        return validated;
    }

    public Uri BuildUri(string relativePath)
    {
        var target = Current;
        var root = new UriBuilder(Uri.UriSchemeHttp, target.Ip, target.Port).Uri;
        return new Uri(root, relativePath.TrimStart('/'));
    }

    private static RestTargetSettings Validate(string? ip, int port)
    {
        var host = (ip ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(host) || host.Any(char.IsWhiteSpace) ||
            Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new ArgumentException("Enter a valid IP address or host name for the REST target.");
        }

        if (port is < 1 or > 65535)
            throw new ArgumentException("REST target port must be between 1 and 65535.");

        return new RestTargetSettings(host, port);
    }
}
