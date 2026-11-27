using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ArtAttack.Server.Data.Entities;

[Table("art_users")]
public class AppUser
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, MaxLength(32)]
    [Column("username")]
    public string Username { get; set; } = string.Empty;

    [Required]
    [Column("password_hash")]
    public string PasswordHash { get; set; } = string.Empty;

    [Column("credits")]
    public int Credits { get; set; } = 2;

    [Column("total_wins")]
    public int TotalWins { get; set; }

    [Column("total_votes_cast")]
    public int TotalVotesCast { get; set; }

    [Column("total_matches_drawn")]
    public int TotalMatchesDrawn { get; set; }

    [Column("created_at_utc")]
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public List<CategoryLeaderboardEntry> LeaderboardEntries { get; set; } = new();
}

[Table("art_categories")]
public class Category
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Required, MaxLength(64)]
    [Column("name")]
    public string Name { get; set; } = string.Empty;

    [MaxLength(200)]
    [Column("description")]
    public string Description { get; set; } = string.Empty;

    [MaxLength(16)]
    [Column("icon")]
    public string Icon { get; set; } = "🎨";

    [MaxLength(16)]
    [Column("accent_color")]
    public string AccentColor { get; set; } = "#8B5CF6";

    public List<ThemePrompt> Themes { get; set; } = new();
    public List<CategoryLeaderboardEntry> LeaderboardEntries { get; set; } = new();
}

[Table("art_themes")]
public class ThemePrompt
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("category_id")]
    public int CategoryId { get; set; }

    [Required, MaxLength(160)]
    [Column("prompt")]
    public string Prompt { get; set; } = string.Empty;

    public Category Category { get; set; } = null!;
}

[Table("art_matches")]
public class MatchRecord
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [MaxLength(16)]
    [Column("room_code")]
    public string RoomCode { get; set; } = string.Empty;

    [MaxLength(80)]
    [Column("room_name")]
    public string RoomName { get; set; } = string.Empty;

    [Column("category_id")]
    public int CategoryId { get; set; }

    [MaxLength(160)]
    [Column("theme_prompt")]
    public string ThemePrompt { get; set; } = string.Empty;

    [Column("winner_user_id")]
    public Guid? WinnerUserId { get; set; }

    [Column("winner_votes")]
    public int WinnerVotes { get; set; }

    [Column("total_drawers")]
    public int TotalDrawers { get; set; }

    [Column("total_voters")]
    public int TotalVoters { get; set; }

    [Column("completed_at_utc")]
    public DateTime CompletedAtUtc { get; set; } = DateTime.UtcNow;

    public Category Category { get; set; } = null!;
    public AppUser? WinnerUser { get; set; }
    public List<MatchSubmission> Submissions { get; set; } = new();
}

[Table("art_match_submissions")]
public class MatchSubmission
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("match_id")]
    public Guid MatchId { get; set; }

    [Column("user_id")]
    public Guid UserId { get; set; }

    [Column("votes_received")]
    public int VotesReceived { get; set; }

    [Column("rank")]
    public int Rank { get; set; }

    [Column("points_earned")]
    public int PointsEarned { get; set; }

    [Column("strokes_json")]
    public string StrokesJson { get; set; } = "[]";

    public MatchRecord Match { get; set; } = null!;
    public AppUser User { get; set; } = null!;
}

[Table("art_category_leaderboards")]
public class CategoryLeaderboardEntry
{
    [Key]
    [Column("id")]
    public Guid Id { get; set; } = Guid.NewGuid();

    [Column("category_id")]
    public int CategoryId { get; set; }

    [Column("user_id")]
    public Guid UserId { get; set; }

    [Column("points")]
    public int Points { get; set; }

    [Column("wins")]
    public int Wins { get; set; }

    [Column("matches_played")]
    public int MatchesPlayed { get; set; }

    [Column("updated_at_utc")]
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public Category Category { get; set; } = null!;
    public AppUser User { get; set; } = null!;
}
