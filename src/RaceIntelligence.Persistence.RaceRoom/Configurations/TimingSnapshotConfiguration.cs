using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class TimingSnapshotConfiguration : IEntityTypeConfiguration<TimingSnapshot>
{
    public void Configure(EntityTypeBuilder<TimingSnapshot> builder)
    {
        builder.ToTable("timing_snapshots");

        builder.Property<Guid>(TimingRepository.RecordingId).HasColumnName("recording_id");
        builder.Property(t => t.SnapshotNumber).HasColumnName("snapshot_number");
        builder.Property(t => t.CapturedAtUtc).HasColumnName("captured_at_utc");
        builder.Property(t => t.SimulationTime).HasColumnName("simulation_time");
        builder.Property(t => t.SecondsRemaining).HasColumnName("seconds_remaining");
        builder.Property(t => t.RaceLengthLaps).HasColumnName("race_length_laps");
        builder.Property(t => t.RaceLengthSeconds).HasColumnName("race_length_seconds");
        builder.Property(t => t.RaceLengthUnit).HasColumnName("race_length_unit").HasColumnType("smallint");
        builder.Property(t => t.PitWindowStatus).HasColumnName("pit_window_status").HasColumnType("smallint");
        builder.Property(t => t.PitWindowStart).HasColumnName("pit_window_start");
        builder.Property(t => t.PitWindowEnd).HasColumnName("pit_window_end");
        builder.Property(t => t.PitWindowUnit).HasColumnName("pit_window_unit").HasColumnType("smallint");
        builder.PrimitiveCollection(t => t.SectorStarts).HasColumnName("sector_starts");
        builder.PrimitiveCollection(t => t.SectorYellows).HasColumnName("sector_yellows");

        builder.HasKey(TimingRepository.RecordingId, nameof(TimingSnapshot.SnapshotNumber));
        builder.HasIndex(TimingRepository.RecordingId, nameof(TimingSnapshot.CapturedAtUtc)).HasDatabaseName("ix_timing_snapshots_recording_captured");
        builder.HasOne<Recording>().WithMany().HasForeignKey(TimingRepository.RecordingId).OnDelete(DeleteBehavior.Restrict);
        // The only rows that go with another. A moment that two have recorded is stored once.
        builder.HasMany(t => t.Cars).WithOne()
            .HasForeignKey(TimingRepository.RecordingId, TimingCarConfiguration.SnapshotNumber)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
