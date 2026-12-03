using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text;
using TuckerAI.Core;

namespace TuckerAI.App.Pages;

public sealed partial class PlayersPage : Page
{
    private List<PlayerProfile> _roster = new();

    public PlayersPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadTeamsAsync();
    }

    private async Task LoadTeamsAsync()
    {
        if (Services.Hub.Teams.Count == 0)
        {
            StatusText.Text = "Loading teams from ESPN's public API...";
            try { await Services.Hub.RefreshTeamsAsync().ConfigureAwait(true); }
            catch (Exception ex)
            {
                StatusText.Text = $"Teams source failed: {ex.Message}. Try again later - Tucker will not show fake rosters.";
                return;
            }
        }
        TeamCombo.ItemsSource = Services.Hub.Teams.OrderBy(t => t.Name).Select(t => t.Name).ToList();
        TeamCombo.SelectedIndex = 0;
        StatusText.Text = "Pick a team and load its roster.";
    }

    private void RefreshTeams_Click(object sender, RoutedEventArgs e) => _ = LoadTeamsAsync();

    private void Team_SelectionChanged(object sender, SelectionChangedEventArgs e) { /* applied on button press */ }

    private string SelectedTeamAbbr()
    {
        var idx = TeamCombo.SelectedIndex;
        if (idx < 0 || idx >= Services.Hub.Teams.Count) return "";
        return Services.Hub.Teams.OrderBy(t => t.Name).ToList()[idx].Abbreviation;
    }

    private async void LoadRoster_Click(object sender, RoutedEventArgs e)
    {
        var abbr = SelectedTeamAbbr();
        if (abbr.Length == 0) return;
        StatusText.Text = $"Loading {abbr} roster...";
        TeamIntelText.Text = "";
        try
        {
            _roster = await Services.Hub.Espn.GetRosterAsync(abbr).ConfigureAwait(true);
            RosterList.ItemsSource = _roster;
            StatusText.Text = _roster.Count == 0
                ? $"No roster data returned for {abbr}. The source may not cover this team right now."
                : $"{_roster.Count} players loaded for {abbr}. Select a player for season stats and a usage projection.";

            await ShowTeamIntelAsync(abbr).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Roster source failed: {ex.Message}";
        }
    }

    /// <summary>Injuries, the next matchup and Tucker's read of it, for one team.</summary>
    private async Task ShowTeamIntelAsync(string abbr)
    {
        try
        {
            var sb = new StringBuilder();
            var injuries = Services.Hub.Injuries
                .Where(i => string.Equals(i.TeamAbbr, abbr, StringComparison.OrdinalIgnoreCase))
                .ToList();
            sb.AppendLine(injuries.Count == 0
                ? "Injuries: none in the data for this team yet."
                : "Injuries: " + string.Join("; ", injuries.Select(i => $"{i.PlayerName} ({i.Position}) {i.Status}")));

            var next = Services.Hub.Scoreboard.FirstOrDefault(g => !g.IsFinished &&
                (string.Equals(g.Home.Abbreviation, abbr, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(g.Away.Abbreviation, abbr, StringComparison.OrdinalIgnoreCase)));

            if (next is null)
            {
                sb.Append("Matchup: no upcoming game in the current data for this team.");
            }
            else
            {
                sb.AppendLine($"Matchup: {next.MatchupLabel} - {next.KickoffLine}"
                              + (string.IsNullOrEmpty(next.Weather) ? "" : $" - weather {next.Weather}"));

                await Services.EnsureSimsAsync(10).ConfigureAwait(true);
                var sim = Services.GetLatestSims(next.Id);
                if (sim is not null)
                {
                    sb.AppendLine(Explain.Short(next, sim));
                    var lineup = _roster
                        .Where(p => p.Position is "QB" or "RB" or "WR" or "TE")
                        .Take(6)
                        .Select(p => p.Name);
                    var projections = sim.Players
                        .Where(p => lineup.Contains(p.Name) && p.Histograms.Count > 0)
                        .OrderByDescending(p => p.Stats("RecYds").mean is var r && !double.IsNaN(r) ? r : 0)
                        .Take(4)
                        .Select(p => $"{p.Name}: {p.ProjectionLine}");
                    if (projections.Any())
                        sb.AppendLine("Projections: " + string.Join(" | ", projections));
                }
                else
                {
                    sb.Append("Tucker has no forecast for this game yet and will retry automatically.");
                }
            }
            TeamIntelText.Text = sb.ToString().TrimEnd();
        }
        catch (Exception ex)
        {
            Services.Log("PlayersPage: team intel failed: " + ex.Message);
            TeamIntelText.Text = "Tucker could not load the team's injuries or matchup just now.";
        }
    }

    private async void Roster_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RosterList.SelectedItem is not PlayerProfile player) return;
        PlayerCard.Visibility = Visibility.Visible;
        PlayerNameText.Text = $"{player.Name} - {player.Position}";
        ProjectionText.Text = "Loading game log from ESPN's public API...";
        GameLogText.Text = "";

        try
        {
            var lines = await Services.Hub.Espn.GetAthleteGameLogAsync(player.Id).ConfigureAwait(true);
            if (lines.Count == 0)
            {
                ProjectionText.Text = "No game-log data is available for this player from the free sources right now. Tucker will not invent statistics.";
                return;
            }

            var input = UsageEstimator.FromGameLines(player, lines);
            var sb = new StringBuilder();
            if (input is null)
            {
                sb.AppendLine("Insufficient data for a usage projection this season.");
            }
            else
            {
                sb.AppendLine($"Usage model (last {Math.Min(5, lines.Count)} games):");
                if (input.Position == "QB")
                    sb.AppendLine($"  Passing: {input.YardsPerAttempt:F1} yards per attempt");
                sb.AppendLine($"  Rush share: {input.CarryShare:P0} of team carries");
                if (input.Position != "QB")
                    sb.AppendLine($"  Target share: {input.TargetShare:P0} of team targets, catch rate {input.CatchRate:P0}");
                sb.AppendLine("Run a full simulation in the Simulation Lab to see game-by-game probability distributions.");
                sb.AppendLine(input.IsStarter ? "Sample: sufficient recent games." : "Sample: small - projections carry wide uncertainty.");
            }
            ProjectionText.Text = sb.ToString();

            var log = new StringBuilder();
            foreach (var l in lines.OrderBy(l => l.DateUtc).Take(10))
            {
                var statParts = new List<string>();
                if (l.PassAtt > 0) statParts.Add($"{l.PassYds} pass yds, {l.PassTd} TD, {l.Ints} INT ({l.PassAtt} att)");
                if (l.RushAtt > 0) statParts.Add($"{l.RushYds} rush yds ({l.RushAtt} car)");
                if (l.Targets > 0 || l.Rec > 0) statParts.Add($"{l.Rec}/{l.Targets} rec, {l.RecYds} yds");
                log.AppendLine($"{l.DateUtc.ToLocalTime():MMM d} vs {l.OppAbbr}: {(statParts.Count > 0 ? string.Join("; ", statParts) : "no offensive stats recorded")}");
            }
            GameLogText.Text = log.ToString();
        }
        catch (Exception ex)
        {
            ProjectionText.Text = $"Game log source failed: {ex.Message}";
        }
    }
}
