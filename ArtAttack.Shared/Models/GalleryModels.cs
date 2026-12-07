namespace ArtAttack.Shared.Models;

public record RandomThemeDto(
    int CategoryId,
    string CategoryName,
    string ThemePrompt);

public class CreateArtworkRequest
{
    public int CategoryId { get; set; }
    public string ThemePrompt { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Caption { get; set; } = string.Empty;
    public string BackgroundHex { get; set; } = "#FFFFFF";
    public List<DrawingStroke> Strokes { get; set; } = new();
}

public class UpdateArtworkRequest
{
    public string Title { get; set; } = string.Empty;
    public string Caption { get; set; } = string.Empty;
}

public class GalleryArtworkDto
{
    public Guid Id { get; set; }
    public Guid AuthorId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string ThemePrompt { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Caption { get; set; } = string.Empty;
    public string BackgroundHex { get; set; } = "#FFFFFF";
    public List<DrawingStroke> Strokes { get; set; } = new();
    public int VoteCount { get; set; }
    public bool HasCurrentUserVoted { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public record VoteToggleResponse(Guid ArtworkId, int VoteCount, bool HasVoted);
