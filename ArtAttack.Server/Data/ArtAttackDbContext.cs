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
    public DbSet<GalleryArtwork> GalleryArtworks => Set<GalleryArtwork>();
    public DbSet<GalleryVote> GalleryVotes => Set<GalleryVote>();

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

        modelBuilder.Entity<GalleryVote>()
            .HasIndex(v => new { v.ArtworkId, v.VoterId })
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

        modelBuilder.Entity<GalleryArtwork>()
            .HasOne(a => a.Author)
            .WithMany(u => u.Artworks)
            .HasForeignKey(a => a.AuthorId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<GalleryArtwork>()
            .HasOne(a => a.Category)
            .WithMany()
            .HasForeignKey(a => a.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<GalleryVote>()
            .HasOne(v => v.Artwork)
            .WithMany(a => a.Votes)
            .HasForeignKey(v => v.ArtworkId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<GalleryVote>()
            .HasOne(v => v.Voter)
            .WithMany()
            .HasForeignKey(v => v.VoterId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
