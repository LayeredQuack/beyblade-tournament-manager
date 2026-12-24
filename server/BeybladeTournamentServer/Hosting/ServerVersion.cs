namespace BeybladeTournamentServer.Hosting;

public static class ServerVersion
{
    private const string Fallback = "0.1.0";

    public static string Read()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Version.txt");
        var version = File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        return version.Length == 0 ? Fallback : version;
    }
}
