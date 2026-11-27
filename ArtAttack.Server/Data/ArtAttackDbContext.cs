using ArtAttack.Server.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArtAttack.Server.Data;

public class ArtAttackDbContext : DbContext
{
    public ArtAttackDbContext(DbContextOptions<ArtAttackDbContext> options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ThemePrompt> Themes => Set<ThemePrompt>();
    public DbSet<MatchRecord> Matches => Set<MatchRecord>();
    public DbSet<MatchSubmission> MatchSubmissions => Set<MatchSubmission>();
    public DbSet<CategoryLeaderboardEntry> CategoryLeaderboards => Set<CategoryLeaderboardEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppUser>()
            .HasIndex(u => u.Username)
            .IsUnique();

        modelBuilder.Entity<Category>()
            .HasIndex(c => c.Name)
            .IsUnique();

        modelBuilder.Entity<CategoryLeaderboardEntry>()
            .HasIndex(e => new { e.CategoryId, e.UserId })
            .IsUnique();

        modelBuilder.Entity<ThemePrompt>()
            .HasOne(t => t.Category)
            .WithMany(c => c.Themes)
            .HasForeignKey(t => t.CategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MatchRecord>()
            .HasOne(m => m.Category)
            .WithMany()
            .HasForeignKey(m => m.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<MatchRecord>()
            .HasOne(m => m.WinnerUser)
            .WithMany()
            .HasForeignKey(m => m.WinnerUserId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<MatchSubmission>()
            .HasOne(s => s.Match)
            .WithMany(m => m.Submissions)
            .HasForeignKey(s => s.MatchId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MatchSubmission>()
            .HasOne(s => s.User)
            .WithMany()
            .HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<CategoryLeaderboardEntry>()
            .HasOne(e => e.Category)
            .WithMany(c => c.LeaderboardEntries)
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<CategoryLeaderboardEntry>()
            .HasOne(e => e.User)
            .WithMany(u => u.LeaderboardEntries)
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
