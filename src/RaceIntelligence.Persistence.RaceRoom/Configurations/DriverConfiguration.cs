using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> builder)
    {
        builder.ToTable("drivers");

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(d => d.SimDriverId).HasColumnName("sim_driver_id");
        builder.Property(d => d.IsComputer).HasColumnName("is_computer");
        builder.Property(d => d.CreatedAt).HasColumnName("created_at");

        builder.HasIndex(d => d.SimDriverId).IsUnique();
    }
}
