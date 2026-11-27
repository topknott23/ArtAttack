namespace ArtAttack.Shared.Models;

public record RegisterRequest(string Username, string Password);

public record LoginRequest(string Username, string Password);

public record AuthResponse(
    Guid UserId,
    string Username,
    int Credits,
    int TotalWins,
    string Token);

public record CategoryRankSummary(
    int CategoryId,
    string CategoryName,
    string CategoryIcon,
    string AccentColor,
    int Points,
    int Wins);

public record UserProfileDto(
    Guid UserId,
    string Username,
    int Credits,
    int TotalWins,
    int TotalVotesCast,
    int TotalMatchesDrawn,
    List<CategoryRankSummary> CategoryRanks);
