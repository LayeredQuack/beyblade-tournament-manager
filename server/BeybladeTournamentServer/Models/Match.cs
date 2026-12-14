namespace BeybladeTournamentServer.Models;

public enum CampaignStatus
{
    Draft,
    Active,
    Completed
}

public class MatchOption
{
    public string Name { get; set; } = string.Empty;
}

public class Match
{
    public string MatchId { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = string.Empty;
    public CampaignStatus Status { get; set; } = CampaignStatus.Draft;
    public List<MatchOption> Options { get; set; } = new();
}