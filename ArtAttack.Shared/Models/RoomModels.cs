namespace ArtAttack.Shared.Models;

public enum RoomPhase
{
    Waiting,
    Drawing,
    Voting,
    Results
}

public enum ParticipantRole
{
    Drawer,
    Voter
}

public class CreateRoomRequest
{
    public string Name { get; set; } = "Art Arena";
    public int MaxDrawers { get; set; } = 2;
    public int MaxVoters { get; set; } = 4;
    public int DrawSeconds { get; set; } = 90;
    public int VoteSeconds { get; set; } = 30;
    public int EntryCreditCost { get; set; } = 1;
    public int? FixedCategoryId { get; set; }
}

public class RoomParticipantDto
{
    public Guid UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public ParticipantRole Role { get; set; }
    public bool HasVoted { get; set; }
    public bool IsHost { get; set; }
    public int Credits { get; set; }
}

public class RoomSummaryDto
{
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public RoomPhase Phase { get; set; }
    public int CurrentDrawers { get; set; }
    public int MaxDrawers { get; set; }
    public int CurrentVoters { get; set; }
    public int MaxVoters { get; set; }
    public int EntryCreditCost { get; set; }
    public int DrawSeconds { get; set; }
    public string? CategoryName { get; set; }
    public string? CategoryIcon { get; set; }
}

public class RoomStateDto
{
    public string RoomCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid HostUserId { get; set; }
    public RoomPhase Phase { get; set; }
    public int MaxDrawers { get; set; }
    public int MaxVoters { get; set; }
    public int DrawSeconds { get; set; }
    public int VoteSeconds { get; set; }
    public int EntryCreditCost { get; set; }
    public int SecondsRemaining { get; set; }
    public int RoundNumber { get; set; }
    public int? FixedCategoryId { get; set; }
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string? CategoryIcon { get; set; }
    public string? CategoryAccentColor { get; set; }
    public string? ThemePrompt { get; set; }
    public List<RoomParticipantDto> Participants { get; set; } = new();
    public List<CanvasSnapshot> Canvases { get; set; } = new();
    public RoundResultDto? LastResult { get; set; }
}

public class SubmissionResultDto
{
    public Guid DrawerId { get; set; }
    public string DrawerName { get; set; } = string.Empty;
    public int Votes { get; set; }
    public int Rank { get; set; }
    public bool IsWinner { get; set; }
    public int PointsEarned { get; set; }
    public CanvasSnapshot Canvas { get; set; } = new();
}

public class RoundResultDto
{
    public Guid MatchId { get; set; }
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string CategoryIcon { get; set; } = string.Empty;
    public string ThemePrompt { get; set; } = string.Empty;
    public List<SubmissionResultDto> Rankings { get; set; } = new();
    public int WinnerPointsAwarded { get; set; }
    public int VoterCreditsAwarded { get; set; }
}

public class RoomActionResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public RoomStateDto? Room { get; set; }
    public int? UpdatedCredits { get; set; }

    public static RoomActionResult Ok(RoomStateDto room, int? updatedCredits = null) =>
        new() { Success = true, Room = room, UpdatedCredits = updatedCredits };

    public static RoomActionResult Fail(string error) =>
        new() { Success = false, Error = error };
}
