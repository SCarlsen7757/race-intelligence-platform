using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class LapConfiguration : IEntityTypeConfiguration<Lap>
{
    // See SessionConfiguration for why this is not a property of Lap.
    internal const string FuelUsed = nameof(FuelUsed);

    public void Configure(EntityTypeBuilder<Lap> builder)
    {
        builder.ToTable("laps");

        // No surrogate key: a lap is uniquely and permanently identified by its position within
        // its recording.
        builder.HasKey(l => new { l.RecordingId, l.LapNumber });

        builder.Property(l => l.RecordingId).HasColumnName("recording_id");
        builder.Property(l => l.LapNumber).HasColumnName("lap_number");
        builder.Property(l => l.LapTime).HasColumnName("lap_time").HasColumnType("interval");
        builder.Property<float?>(FuelUsed).HasColumnName("fuel_used");
        builder.Property(l => l.QualityScore).HasColumnName("quality_score");
        builder.Property(l => l.IsValid).HasColumnName("is_valid").IsRequired();
    }
}
