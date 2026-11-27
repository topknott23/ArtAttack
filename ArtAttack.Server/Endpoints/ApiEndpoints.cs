using System.Security.Claims;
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
                Credits = 2, // 2 starter credits so players can jump right in or earn more by voting!
                CreatedAtUtc = DateTime.UtcNow
            };
            user.PasswordHash = hasher.HashPassword(user, password);

            db.Users.Add(user);
            await db.SaveChangesAsync();

            var token = jwt.GenerateToken(user);
            return Results.Ok(new AuthResponse(user.Id, user.Username, user.Credits, user.TotalWins, token));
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
            return Results.Ok(new AuthResponse(user.Id, user.Username, user.Credits, user.TotalWins, token));
        });

        auth.MapGet("/me", [Authorize] async (ClaimsPrincipal principal, ArtAttackDbContext db) =>
        {
            var idStr = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!Guid.TryParse(idStr, out var userId))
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
                user.Credits,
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
}
