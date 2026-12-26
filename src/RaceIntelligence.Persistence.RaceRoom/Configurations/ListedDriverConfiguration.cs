using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class ListedDriverConfiguration : IEntityTypeConfiguration<ListedDriver>
{
    public void Configure(EntityTypeBuilder<ListedDriver> builder)
    {
        builder.ToTable("listed_drivers");
        builder.Property(d => d.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(d => d.Forename).HasColumnName("forename");
        builder.Property(d => d.Surname).HasColumnName("surname");
    }
}
