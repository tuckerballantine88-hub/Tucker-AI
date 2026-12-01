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
        try
        {
            _roster = await Services.Hub.Espn.GetRosterAsync(abbr).ConfigureAwait(true);
            RosterList.ItemsSource = _roster;
            StatusText.Text = _roster.Count == 0
                ? $"No roster data returned for {abbr}. The source may not cover this team right now."
                : $"{_roster.Count} players loaded for {abbr}. Select a player for season stats and usage projections.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Roster source failed: {ex.Message}";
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
