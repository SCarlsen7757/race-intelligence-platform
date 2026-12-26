using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class LiveryConfiguration : IEntityTypeConfiguration<Livery>
{
    public void Configure(EntityTypeBuilder<Livery> builder)
    {
        builder.ToTable("liveries");
        builder.Property(l => l.Id).HasColumnName("id").HasConversion<SimIdConverter>().ValueGeneratedNever();
        builder.Property(l => l.Name).HasColumnName("name");
        builder.Property(l => l.CarId).HasColumnName("car_id").HasConversion<SimIdConverter>();
        builder.Property(l => l.TeamId).HasColumnName("team_id");
        builder.Property(l => l.TeamName).HasColumnName("team_name");

        builder.HasOne<Car>().WithMany().HasForeignKey(l => l.CarId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Team>().WithMany().HasForeignKey(l => l.TeamId).OnDelete(DeleteBehavior.Restrict);
    }
}
