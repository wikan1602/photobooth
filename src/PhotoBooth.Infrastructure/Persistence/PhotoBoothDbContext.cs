using Microsoft.EntityFrameworkCore;

namespace PhotoBooth.Infrastructure.Persistence;

/// <summary>
/// The booth's SQLite database. The schema is created with <c>EnsureCreated</c> (no migrations yet: this is a
/// portfolio MVP; a schema change means deleting the database file).
/// </summary>
public sealed class PhotoBoothDbContext : DbContext
{
    public PhotoBoothDbContext(DbContextOptions<PhotoBoothDbContext> options) : base(options)
    {
    }

    public DbSet<SessionEntity> Sessions => Set<SessionEntity>();

    public DbSet<SettingsEntity> Settings => Set<SettingsEntity>();

    public DbSet<TemplatePreferenceEntity> TemplatePreferences => Set<TemplatePreferenceEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SessionEntity>(e =>
        {
            e.ToTable("Sessions");
            e.HasKey(s => s.Id);
            e.HasIndex(s => s.StartedAtUnixMs);
            e.Property(s => s.Outcome).HasMaxLength(32);
            e.Property(s => s.CurrencyCode).HasMaxLength(8);
        });
        modelBuilder.Entity<SettingsEntity>(e =>
        {
            e.ToTable("Settings");
            e.HasKey(s => s.Id);
        });
        modelBuilder.Entity<TemplatePreferenceEntity>(e =>
        {
            e.ToTable("TemplatePreferences");
            e.HasKey(t => t.TemplateId);
        });
    }
}

/// <summary>
/// Times are stored as Unix milliseconds (UTC): SQLite has no date type and EF Core cannot compare
/// <see cref="DateTimeOffset"/> values in SQLite queries.
/// </summary>
public sealed class SessionEntity
{
    public Guid Id { get; set; }

    public long StartedAtUnixMs { get; set; }

    public long EndedAtUnixMs { get; set; }

    public string Outcome { get; set; } = string.Empty;

    public bool Paid { get; set; }

    public string? PaymentId { get; set; }

    public long AmountMinor { get; set; }

    public string CurrencyCode { get; set; } = string.Empty;

    public int ShotsTaken { get; set; }

    public string? TemplateId { get; set; }

    public string? Filter { get; set; }

    public string? StripPath { get; set; }
}

/// <summary>One row (Id = 1) holding the booth settings as JSON, so new settings need no schema change.</summary>
public sealed class SettingsEntity
{
    public int Id { get; set; }

    public string Json { get; set; } = "{}";
}

public sealed class TemplatePreferenceEntity
{
    public string TemplateId { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public bool IsDefault { get; set; }

    /// <summary>JSON array of strings or nulls, one per text line.</summary>
    public string TextOverridesJson { get; set; } = "[]";
}
