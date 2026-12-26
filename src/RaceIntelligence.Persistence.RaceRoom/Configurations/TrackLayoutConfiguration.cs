using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class TrackLayoutConfiguration : IEntityTypeConfiguration<TrackLayout>
{
    public void Configure(EntityTypeBuilder<TrackLayout> builder)
    {
        builder.ToTable("track_layouts");
        builder.Property(l => l.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(l => l.TrackId).HasColumnName("track_id");
        builder.Property(l => l.Name).HasColumnName("name");
        builder.Property(l => l.MaxVehicles).HasColumnName("max_vehicles");

        builder.HasOne(l => l.Track).WithMany().HasForeignKey(l => l.TrackId).OnDelete(DeleteBehavior.Restrict);
    }
}
