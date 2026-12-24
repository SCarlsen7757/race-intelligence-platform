using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class LapConfiguration : IEntityTypeConfiguration<Lap>
{
    // See SessionConfiguration for why this is not a property of Lap.
    internal const string FuelUsed = nameof(FuelUsed);

    public void Configure(EntityTypeBuilder<Lap> builder)
    {
        builder.ToTable("laps");

        // No surrogate key: a car has one lap with a number.
        builder.HasKey(l => new { l.SessionId, l.EntryNumber, l.LapNumber });

        builder.Property(l => l.SessionId).HasColumnName("session_id");
        builder.Property(l => l.EntryNumber).HasColumnName("entry_number");
        builder.Property(l => l.LapNumber).HasColumnName("lap_number");
        builder.Property(l => l.RecordingId).HasColumnName("recording_id");
        builder.Property(l => l.LapTime).HasColumnName("lap_time").HasColumnType("interval");
        builder.PrimitiveCollection(l => l.SectorTimesMs).HasColumnName("sector_times_ms");
        builder.Property<float?>(FuelUsed).HasColumnName("fuel_used");
        builder.Property(l => l.QualityScore).HasColumnName("quality_score");
        builder.Property(l => l.IsValid).HasColumnName("is_valid");
        builder.Property(l => l.Position).HasColumnName("position");
        builder.Property(l => l.CrossedAt).HasColumnName("crossed_at");
        builder.Property(l => l.GameSeconds).HasColumnName("game_seconds");
        builder.Property(l => l.TimedBy).HasColumnName("timed_by");

        builder.HasOne<SessionEntry>().WithMany()
            .HasForeignKey(nameof(Lap.SessionId), nameof(Lap.EntryNumber))
            .OnDelete(DeleteBehavior.Restrict);
    }
}
