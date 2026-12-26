using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class CarConfiguration : IEntityTypeConfiguration<Car>
{
    public void Configure(EntityTypeBuilder<Car> builder)
    {
        builder.ToTable("cars");
        builder.Property(c => c.Id).HasColumnName("id").HasConversion<SimIdConverter>().ValueGeneratedNever();
        builder.Property(c => c.Name).HasColumnName("name");
        builder.Property(c => c.Brand).HasColumnName("brand");
        builder.Property(c => c.CarClassId).HasColumnName("car_class_id");
        builder.Property(c => c.ManufacturerId).HasColumnName("manufacturer_id");
        builder.Property(c => c.DefaultLiveryId).HasColumnName("default_livery_id").HasConversion<SimIdConverter>();

        builder.HasOne<CarClass>().WithMany().HasForeignKey(c => c.CarClassId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Manufacturer>().WithMany().HasForeignKey(c => c.ManufacturerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Livery>().WithMany().HasForeignKey(c => c.DefaultLiveryId).OnDelete(DeleteBehavior.Restrict);
    }
}
