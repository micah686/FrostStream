using DataBridge.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Shared.Database;

namespace DataBridge.Data;

public sealed class FrostStreamUserConfiguration : IEntityTypeConfiguration<FrostStreamUserEntity>
{
    public void Configure(EntityTypeBuilder<FrostStreamUserEntity> builder)
    {
        builder.ToTable("froststream_users", "auth");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        // Both checksummed baselines retain the legacy column and index names.
        // The value is the stable FrostStream subject, independent of the external issuer.
        builder.Property(x => x.SubjectId).HasColumnName("authentik_subject_id").HasMaxLength(255).IsRequired();
        builder.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(255).IsRequired();
        builder.Property(x => x.LastSeenAt).HasColumnName("last_seen_at").HasPersistenceType("timestamp with time zone");
        builder.Property(x => x.Preferences).IsConcurrencyToken().HasColumnName("preferences").HasPersistenceType("jsonb");
        // The app always sets CreatedAt from the injected clock on insert, so EF persists that value
        // verbatim and echoes it back (no store-generated readback dance). The DB column keeps its own
        // CURRENT_TIMESTAMP default (baseline) as a safety net for any non-EF inserts.
        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasPersistenceType("timestamp with time zone")
            .ValueGeneratedNever()
            .IsRequired();
        builder.Property(x => x.LastUpdated).HasColumnName("last_updated").HasPersistenceType("timestamp with time zone");

        builder.HasIndex(x => x.SubjectId)
            .HasDatabaseName("ux_froststream_users_authentik_subject_id")
            .IsUnique();
    }
}
