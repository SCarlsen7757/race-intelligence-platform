using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class TimingCarConfiguration : IEntityTypeConfiguration<TimingCar>
{
    internal const string SnapshotNumber = nameof(SnapshotNumber);

    public void Configure(EntityTypeBuilder<TimingCar> builder)
    {
        builder.ToTable("timing_cars");

        builder.Property<Guid>(TimingRepository.RecordingId).HasColumnName("session_id");
        builder.Property<int>(SnapshotNumber).HasColumnName("snapshot_number");
        builder.Property(t => t.EntryNumber).HasColumnName("entry_number");
        builder.Property(t => t.Position).HasColumnName("position");
        builder.Property(t => t.PositionInClass).HasColumnName("position_in_class");
        builder.Property(t => t.CompletedLaps).HasColumnName("completed_laps");
        builder.Property(t => t.TrackPositionFraction).HasColumnName("track_position_fraction");
        builder.Property(t => t.Sector).HasColumnName("sector");
        builder.Property(t => t.CurrentLapTimeMs).HasColumnName("current_lap_time_ms");
        builder.Property(t => t.PreviousLapTimeMs).HasColumnName("previous_lap_time_ms");
        builder.Property(t => t.BestLapTimeMs).HasColumnName("best_lap_time_ms");
        builder.Property(t => t.CurrentLapValid).HasColumnName("current_lap_valid");
        builder.PrimitiveCollection(t => t.CurrentSectorTimesMs).HasColumnName("current_sector_times_ms");
        builder.PrimitiveCollection(t => t.PreviousSectorTimesMs).HasColumnName("previous_sector_times_ms");
        builder.PrimitiveCollection(t => t.BestSectorTimesMs).HasColumnName("best_sector_times_ms");
        builder.Property(t => t.GapToCarAheadMs).HasColumnName("gap_to_car_ahead_ms");
        builder.Property(t => t.GapToCarBehindMs).HasColumnName("gap_to_car_behind_ms");
        builder.Property(t => t.InPitLane).HasColumnName("in_pit_lane");
        builder.Property(t => t.PitLaneState).HasColumnName("pit_lane_state").HasColumnType("smallint");
        builder.Property(t => t.PitStopStatus).HasColumnName("pit_stop_status").HasColumnType("smallint");
        builder.Property(t => t.PitStopCount).HasColumnName("pit_stop_count");
        builder.Property(t => t.FinishStatus).HasColumnName("finish_status").HasColumnType("smallint");
        builder.Property(t => t.PenaltyCount).HasColumnName("penalty_count");

        builder.HasKey(TimingRepository.RecordingId, SnapshotNumber, nameof(TimingCar.EntryNumber));
        builder.HasOne<TimingEntry>().WithMany()
            .HasForeignKey(TimingRepository.RecordingId, nameof(TimingCar.EntryNumber))
            .OnDelete(DeleteBehavior.Restrict);
    }
}
