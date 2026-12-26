using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class CarClassConfiguration : IEntityTypeConfiguration<CarClass>
{
    public void Configure(EntityTypeBuilder<CarClass> builder)
    {
        builder.ToTable("car_classes");
        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.Name).HasColumnName("name");
        builder.Property(c => c.PerformanceIndex).HasColumnName("performance_index");
    }
}
