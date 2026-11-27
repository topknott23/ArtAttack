namespace ArtAttack.Shared.Models;

public record CategoryDto(
    int Id,
    string Name,
    string Description,
    string Icon,
    string AccentColor,
    int ThemeCount);

public record LeaderboardEntryDto(
    int Rank,
    Guid UserId,
    string Username,
    int Points,
    int Wins,
    int MatchesPlayed);

public record CategoryLeaderboardDto(
    int CategoryId,
    string CategoryName,
    string Icon,
    string AccentColor,
    List<LeaderboardEntryDto> Entries);

public record RecentMatchDto(
    Guid MatchId,
    string CategoryName,
    string CategoryIcon,
    string ThemePrompt,
    string WinnerName,
    int WinnerVotes,
    int TotalDrawers,
    int TotalVoters,
    DateTime CompletedAtUtc);
