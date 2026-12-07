namespace ArtAttack.Shared.Models;

public enum RoomPhase
{
    Waiting,
    Drawing,
    Voting,
    Results
}

public enum ThemeDistributionMode
{
    SharedTheme,
    IndividualRandomThemes
}

public class CreateRoomRequest
{
    public string Name { get; set; } = "Art Room";
    public int MaxPlayers { get; set; } = 8;
    public int TotalRounds { get; set; } = 3;
    public int DrawSeconds { get; set; } = 90;
    public int VoteSeconds { get; set; } = 30;
    public ThemeDistributionMode ThemeMode { get; set; } = ThemeDistributionMode.SharedTheme;
    public int? FixedCategoryId { get; set; }
}

public class RoomParticipantDto
{
    public Guid UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public bool HasVoted { get; set; }
    public bool IsHost { get; set; }
    public int MatchPoints { get; set; }
    public string? AssignedPrompt { get; set; }
}

public class RoomSummaryDto
{
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public RoomPhase Phase { get; set; }
    public int CurrentPlayers { get; set; }
    public int MaxPlayers { get; set; }
    public int CurrentRound { get; set; }
    public int TotalRounds { get; set; }
    public int DrawSeconds { get; set; }
    public ThemeDistributionMode ThemeMode { get; set; }
    public string? CategoryName { get; set; }
}

public class RoomStateDto
{
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid HostUserId { get; set; }
    public RoomPhase Phase { get; set; }
    public int MaxPlayers { get; set; }
    public int TotalRounds { get; set; }
    public int RoundNumber { get; set; }
    public bool IsMatchComplete { get; set; }
    public int DrawSeconds { get; set; }
    public int VoteSeconds { get; set; }
    public int SecondsRemaining { get; set; }
    public ThemeDistributionMode ThemeMode { get; set; }
    public int? FixedCategoryId { get; set; }
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? ThemePrompt { get; set; }
    public List<RoomParticipantDto> Participants { get; set; } = new();
    public List<CanvasSnapshot> Canvases { get; set; } = new();
    public RoundResultDto? LastResult { get; set; }
}

public class SubmissionResultDto
{
    public Guid DrawerId { get; set; }
    public string DrawerName { get; set; } = string.Empty;
    public string PromptDrawn { get; set; } = string.Empty;
    public int Votes { get; set; }
    public int Rank { get; set; }
    public bool IsWinner { get; set; }
    public int PointsEarned { get; set; }
    public CanvasSnapshot Canvas { get; set; } = new();
}

public class MatchStandingDto
{
    public int Rank { get; set; }
    public Guid UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public int MatchPoints { get; set; }
}

public class RoundResultDto
{
    public Guid MatchId { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string ThemePrompt { get; set; } = string.Empty;
    public List<SubmissionResultDto> Rankings { get; set; } = new();
    public List<MatchStandingDto> MatchStandings { get; set; } = new();
    public int WinnerPointsAwarded { get; set; }
    public bool IsFinalRound { get; set; }
}

public class RoomActionResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public RoomStateDto? Room { get; set; }

    public static RoomActionResult Ok(RoomStateDto room) =>
        new() { Success = true, Room = room };

    public static RoomActionResult Fail(string error) =>
        new() { Success = false, Error = error };
}
