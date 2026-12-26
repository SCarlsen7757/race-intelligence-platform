using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class LiveryDriverConfiguration : IEntityTypeConfiguration<LiveryDriver>
{
    public void Configure(EntityTypeBuilder<LiveryDriver> builder)
    {
        builder.ToTable("livery_drivers");
        builder.Property(d => d.LiveryId).HasColumnName("livery_id").HasConversion<SimIdConverter>();
        builder.Property(d => d.ListedDriverId).HasColumnName("listed_driver_id");

        builder.HasKey(d => new { d.LiveryId, d.ListedDriverId });
        builder.HasOne<Livery>().WithMany().HasForeignKey(d => d.LiveryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ListedDriver>().WithMany().HasForeignKey(d => d.ListedDriverId).OnDelete(DeleteBehavior.Restrict);
    }
}
