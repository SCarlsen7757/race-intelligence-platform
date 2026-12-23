using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Configurations;

public sealed class CollectorKeyConfiguration : IEntityTypeConfiguration<CollectorKey>
{
    public void Configure(EntityTypeBuilder<CollectorKey> builder)
    {
        builder.ToTable("collector_key");

        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(k => k.PersonId).HasColumnName("person_id");
        builder.Property(k => k.Label).HasColumnName("label");
        builder.Property(k => k.Digest).HasColumnName("digest");
        builder.Property(k => k.CreatedAt).HasColumnName("created_at");
        builder.Property(k => k.RevokedAt).HasColumnName("revoked_at");

        builder.HasIndex(k => k.Digest).IsUnique();
        builder.HasIndex(k => k.PersonId);
    }
}
