using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class DriverNameConfiguration : IEntityTypeConfiguration<DriverName>
{
    public void Configure(EntityTypeBuilder<DriverName> builder)
    {
        builder.ToTable("driver_names");

        builder.HasKey(n => new { n.DriverId, n.Name });
        builder.Property(n => n.DriverId).HasColumnName("driver_id");
        builder.Property(n => n.Name).HasColumnName("name");
        builder.Property(n => n.FirstSeenAt).HasColumnName("first_seen_at");
        builder.Property(n => n.LastSeenAt).HasColumnName("last_seen_at");

        builder.HasOne<Driver>().WithMany().HasForeignKey(n => n.DriverId).OnDelete(DeleteBehavior.Restrict);
    }
}
