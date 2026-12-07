using System.Security.Claims;
using System.Text.Json;
using ArtAttack.Server.Data;
using ArtAttack.Server.Data.Entities;
using ArtAttack.Server.Services;
using ArtAttack.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ArtAttack.Server.Endpoints;

public static class ApiEndpoints
{
    public static void MapArtAttackApis(this WebApplication app)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/register", async (
            RegisterRequest req,
            ArtAttackDbContext db,
            PasswordHasher<AppUser> hasher,
            JwtTokenService jwt) =>
        {
            var username = req.Username?.Trim() ?? string.Empty;
            var password = req.Password ?? string.Empty;

            if (username.Length < 3 || username.Length > 24)
                return Results.BadRequest(new { error = "Username must be between 3 and 24 characters." });

            if (password.Length < 4)
                return Results.BadRequest(new { error = "Password must be at least 4 characters." });

            var normalized = username.ToLowerInvariant();
            var exists = await db.Users.AnyAsync(u => u.Username.ToLower() == normalized);
            if (exists)
                return Results.Conflict(new { error = "That username is already taken." });

            var user = new AppUser
            {
                Username = username,
                CreatedAtUtc = DateTime.UtcNow
            };
            user.PasswordHash = hasher.HashPassword(user, password);

            db.Users.Add(user);
            await db.SaveChangesAsync();

            var token = jwt.GenerateToken(user);
            return Results.Ok(new AuthResponse(user.Id, user.Username, user.TotalWins, token));
        });

        auth.MapPost("/login", async (
            LoginRequest req,
            ArtAttackDbContext db,
            PasswordHasher<AppUser> hasher,
            JwtTokenService jwt) =>
        {
            var username = req.Username?.Trim().ToLowerInvariant() ?? string.Empty;
            var user = await db.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == username);
            if (user is null)
                return Results.Unauthorized();

            var result = hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password ?? string.Empty);
            if (result == PasswordVerificationResult.Failed)
                return Results.Unauthorized();

            var token = jwt.GenerateToken(user);
            return Results.Ok(new AuthResponse(user.Id, user.Username, user.TotalWins, token));
        });

        auth.MapGet("/me", [Authorize] async (ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            if (!TryGetUserId(principal, out var userId))
                return Results.Unauthorized();

            var user = await db.Users
                .Include(u => u.LeaderboardEntries)
                .ThenInclude(e => e.Category)
                .FirstOrDefaultAsync(u => u.Id == userId);

            if (user is null) return Results.NotFound();

            var ranks = user.LeaderboardEntries
                .OrderByDescending(e => e.Points)
                .Select(e => new CategoryRankSummary(
                    e.CategoryId,
                    e.Category.Name,
                    e.Category.Icon,
                    e.Category.AccentColor,
                    e.Points,
                    e.Wins))
                .ToList();

            return Results.Ok(new UserProfileDto(
                user.Id,
                user.Username,
                user.TotalWins,
                user.TotalVotesCast,
                user.TotalMatchesDrawn,
                ranks));
        });

        app.MapGet("/api/categories", async (ArtAttackDbContext db) =>
        {
            var cats = await db.Categories
                .Include(c => c.Themes)
                .OrderBy(c => c.Id)
                .Select(c => new CategoryDto(
                    c.Id,
                    c.Name,
                    c.Description,
                    c.Icon,
                    c.AccentColor,
                    c.Themes.Count))
                .ToListAsync();

            return Results.Ok(cats);
        });

        app.MapGet("/api/themes/random", async (int? categoryId, ArtAttackDbContext db) =>
        {
            var query = db.Themes.Include(t => t.Category).AsQueryable();
            if (categoryId.HasValue)
                query = query.Where(t => t.CategoryId == categoryId.Value);

            var themes = await query.ToListAsync();
            if (themes.Count == 0)
                return Results.NotFound(new { error = "No themes available." });

            var picked = themes[Random.Shared.Next(themes.Count)];
            return Results.Ok(new RandomThemeDto(picked.CategoryId, picked.Category.Name, picked.Prompt));
        });

        // ================= GALLERY CRUD & VOTING =================
        var gallery = app.MapGroup("/api/gallery");

        gallery.MapGet("/", async (int? categoryId, ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            TryGetUserId(principal, out var currentUserId);

            var query = db.GalleryArtworks
                .Include(a => a.Author)
                .Include(a => a.Category)
                .Include(a => a.Votes)
                .AsQueryable();

            if (categoryId.HasValue)
                query = query.Where(a => a.CategoryId == categoryId.Value);

            var items = await query
                .OrderByDescending(a => a.CreatedAtUtc)
                .Take(40)
                .ToListAsync();

            var dtos = items.Select(a => new GalleryArtworkDto
            {
                Id = a.Id,
                AuthorId = a.AuthorId,
                AuthorName = a.Author.Username,
                CategoryId = a.CategoryId,
                CategoryName = a.Category.Name,
                ThemePrompt = a.ThemePrompt,
                Title = a.Title,
                Caption = a.Caption,
                BackgroundHex = a.BackgroundHex,
                Strokes = DeserializeStrokes(a.StrokesJson),
                VoteCount = a.Votes.Count,
                HasCurrentUserVoted = currentUserId != Guid.Empty && a.Votes.Any(v => v.VoterId == currentUserId),
                CreatedAtUtc = a.CreatedAtUtc
            }).ToList();

            return Results.Ok(dtos);
        });

        gallery.MapPost("/", [Authorize] async (CreateArtworkRequest req, ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            if (!TryGetUserId(principal, out var userId))
                return Results.Unauthorized();

            var title = req.Title?.Trim() ?? string.Empty;
            var caption = req.Caption?.Trim() ?? string.Empty;
            var prompt = req.ThemePrompt?.Trim() ?? string.Empty;

            if (title.Length < 2 || title.Length > 80)
                return Results.BadRequest(new { error = "Title must be between 2 and 80 characters." });

            if (req.Strokes is null || req.Strokes.Count == 0)
                return Results.BadRequest(new { error = "Draw at least one stroke on the WebGL canvas before publishing." });

            var category = await db.Categories.FindAsync(req.CategoryId);
            if (category is null)
                return Results.BadRequest(new { error = "Invalid category selected." });

            var user = await db.Users.FindAsync(userId);
            if (user is null) return Results.Unauthorized();

            var artwork = new GalleryArtwork
            {
                AuthorId = userId,
                CategoryId = category.Id,
                ThemePrompt = string.IsNullOrEmpty(prompt) ? "Free Sketch" : prompt[..Math.Min(160, prompt.Length)],
                Title = title,
                Caption = caption.Length > 240 ? caption[..240] : caption,
                BackgroundHex = string.IsNullOrWhiteSpace(req.BackgroundHex) ? "#FFFFFF" : req.BackgroundHex,
                StrokesJson = JsonSerializer.Serialize(req.Strokes),
                CreatedAtUtc = DateTime.UtcNow
            };

            db.GalleryArtworks.Add(artwork);
            user.TotalMatchesDrawn += 1;

            // Award +5 participation points in that category leaderboard
            var lb = await db.CategoryLeaderboards
                .FirstOrDefaultAsync(e => e.CategoryId == category.Id && e.UserId == userId);
            if (lb is null)
            {
                db.CategoryLeaderboards.Add(new CategoryLeaderboardEntry
                {
                    CategoryId = category.Id,
                    UserId = userId,
                    Points = 5,
                    Wins = 0,
                    MatchesPlayed = 1,
                    UpdatedAtUtc = DateTime.UtcNow
                });
            }
            else
            {
                lb.Points += 5;
                lb.MatchesPlayed += 1;
                lb.UpdatedAtUtc = DateTime.UtcNow;
            }

            await db.SaveChangesAsync();

            return Results.Ok(new GalleryArtworkDto
            {
                Id = artwork.Id,
                AuthorId = userId,
                AuthorName = user.Username,
                CategoryId = category.Id,
                CategoryName = category.Name,
                ThemePrompt = artwork.ThemePrompt,
                Title = artwork.Title,
                Caption = artwork.Caption,
                BackgroundHex = artwork.BackgroundHex,
                Strokes = req.Strokes,
                VoteCount = 0,
                HasCurrentUserVoted = false,
                CreatedAtUtc = artwork.CreatedAtUtc
            });
        });

        gallery.MapPut("/{id:guid}", [Authorize] async (Guid id, UpdateArtworkRequest req, ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            if (!TryGetUserId(principal, out var userId))
                return Results.Unauthorized();

            var title = req.Title?.Trim() ?? string.Empty;
            var caption = req.Caption?.Trim() ?? string.Empty;
            if (title.Length < 2 || title.Length > 80)
                return Results.BadRequest(new { error = "Title must be between 2 and 80 characters." });

            var artwork = await db.GalleryArtworks.FindAsync(id);
            if (artwork is null) return Results.NotFound(new { error = "Artwork not found." });
            if (artwork.AuthorId != userId) return Results.Forbid();

            artwork.Title = title;
            artwork.Caption = caption.Length > 240 ? caption[..240] : caption;
            await db.SaveChangesAsync();

            return Results.Ok(new { artwork.Id, artwork.Title, artwork.Caption });
        });

        gallery.MapDelete("/{id:guid}", [Authorize] async (Guid id, ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            if (!TryGetUserId(principal, out var userId))
                return Results.Unauthorized();

            var artwork = await db.GalleryArtworks.FindAsync(id);
            if (artwork is null) return Results.NotFound(new { error = "Artwork not found." });
            if (artwork.AuthorId != userId) return Results.Forbid();

            db.GalleryArtworks.Remove(artwork);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        gallery.MapPost("/{id:guid}/vote", [Authorize] async (Guid id, ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            if (!TryGetUserId(principal, out var userId))
                return Results.Unauthorized();

            var artwork = await db.GalleryArtworks
                .Include(a => a.Votes)
                .FirstOrDefaultAsync(a => a.Id == id);
            if (artwork is null) return Results.NotFound(new { error = "Artwork not found." });
            if (artwork.AuthorId == userId)
                return Results.BadRequest(new { error = "You cannot vote for your own artwork." });

            var existingVote = artwork.Votes.FirstOrDefault(v => v.VoterId == userId);
            var lb = await db.CategoryLeaderboards
                .FirstOrDefaultAsync(e => e.CategoryId == artwork.CategoryId && e.UserId == artwork.AuthorId);

            bool nowVoted;
            if (existingVote is not null)
            {
                db.GalleryVotes.Remove(existingVote);
                if (lb is not null) lb.Points = Math.Max(0, lb.Points - 10);
                nowVoted = false;
            }
            else
            {
                db.GalleryVotes.Add(new GalleryVote
                {
                    ArtworkId = artwork.Id,
                    VoterId = userId,
                    CreatedAtUtc = DateTime.UtcNow
                });
                var voter = await db.Users.FindAsync(userId);
                if (voter is not null) voter.TotalVotesCast += 1;

                if (lb is null)
                {
                    db.CategoryLeaderboards.Add(new CategoryLeaderboardEntry
                    {
                        CategoryId = artwork.CategoryId,
                        UserId = artwork.AuthorId,
                        Points = 10,
                        Wins = 0,
                        MatchesPlayed = 1,
                        UpdatedAtUtc = DateTime.UtcNow
                    });
                }
                else
                {
                    lb.Points += 10;
                    lb.UpdatedAtUtc = DateTime.UtcNow;
                }
                nowVoted = true;
            }

            await db.SaveChangesAsync();
            var newCount = await db.GalleryVotes.CountAsync(v => v.ArtworkId == artwork.Id);
            return Results.Ok(new VoteToggleResponse(artwork.Id, newCount, nowVoted));
        });

        // ================= LEADERBOARDS & RECENT MATCHES =================
        app.MapGet("/api/leaderboards", async (ArtAttackDbContext db) =>
        {
            var categories = await db.Categories
                .Include(c => c.LeaderboardEntries)
                .ThenInclude(e => e.User)
                .OrderBy(c => c.Id)
                .ToListAsync();

            var result = categories.Select(c => new CategoryLeaderboardDto(
                c.Id,
                c.Name,
                c.Icon,
                c.AccentColor,
                c.LeaderboardEntries
                    .OrderByDescending(e => e.Points)
                    .ThenByDescending(e => e.Wins)
                    .Take(25)
                    .Select((e, idx) => new LeaderboardEntryDto(
                        idx + 1,
                        e.UserId,
                        e.User.Username,
                        e.Points,
                        e.Wins,
                        e.MatchesPlayed))
                    .ToList()))
                .ToList();

            return Results.Ok(result);
        });

        app.MapGet("/api/leaderboards/overall", async (ArtAttackDbContext db) =>
        {
            var grouped = await db.CategoryLeaderboards
                .Include(e => e.User)
                .GroupBy(e => new { e.UserId, e.User.Username })
                .Select(g => new
                {
                    g.Key.UserId,
                    g.Key.Username,
                    Points = g.Sum(x => x.Points),
                    Wins = g.Sum(x => x.Wins),
                    MatchesPlayed = g.Sum(x => x.MatchesPlayed)
                })
                .OrderByDescending(x => x.Points)
                .ThenByDescending(x => x.Wins)
                .Take(25)
                .ToListAsync();

            var entries = grouped
                .Select((x, idx) => new LeaderboardEntryDto(
                    idx + 1, x.UserId, x.Username, x.Points, x.Wins, x.MatchesPlayed))
                .ToList();

            return Results.Ok(entries);
        });

        app.MapGet("/api/matches/recent", async (ArtAttackDbContext db) =>
        {
            var recent = await db.Matches
                .Include(m => m.Category)
                .Include(m => m.WinnerUser)
                .OrderByDescending(m => m.CompletedAtUtc)
                .Take(12)
                .Select(m => new RecentMatchDto(
                    m.Id,
                    m.Category.Name,
                    m.Category.Icon,
                    m.ThemePrompt,
                    m.WinnerUser != null ? m.WinnerUser.Username : "Tie",
                    m.WinnerVotes,
                    m.TotalDrawers,
                    m.TotalVoters,
                    m.CompletedAtUtc))
                .ToListAsync();

            return Results.Ok(recent);
        });
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out Guid userId)
    {
        var idStr = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(idStr, out userId);
    }

    private static List<DrawingStroke> DeserializeStrokes(string json)
    {
        try { return JsonSerializer.Deserialize<List<DrawingStroke>>(json) ?? new(); }
        catch { return new(); }
    }
}
