using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class SessionEntryConfiguration : IEntityTypeConfiguration<SessionEntry>
{
    public void Configure(EntityTypeBuilder<SessionEntry> builder)
    {
        builder.ToTable("session_entries");

        builder.Property<Guid>(TimingRepository.SessionId).HasColumnName("session_id");
        builder.Property(t => t.EntryNumber).HasColumnName("entry_number");
        builder.Property(t => t.DriverId).HasColumnName("driver_id");
        // Both belong to the driver.
        builder.Ignore(t => t.SimDriverId);
        builder.Ignore(t => t.IsComputer);
        builder.Property(t => t.DisplayName).HasColumnName("display_name");
        builder.Property(t => t.CarNumber).HasColumnName("car_number");
        builder.Property(t => t.SimCarId).HasColumnName("sim_car_id");
        builder.Property(t => t.SimCarClassId).HasColumnName("sim_car_class_id");
        builder.Property(t => t.SimManufacturerId).HasColumnName("sim_manufacturer_id");
        builder.Property(t => t.LastSeenAtUtc).HasColumnName("last_seen_at_utc");
        builder.Property(t => t.Position).HasColumnName("position");
        builder.Property(t => t.PositionInClass).HasColumnName("position_in_class");
        builder.Property(t => t.GridPosition).HasColumnName("grid_position");
        builder.Property(t => t.CompletedLaps).HasColumnName("completed_laps");
        builder.Property(t => t.FinishStatus).HasColumnName("finish_status").HasColumnType("smallint");
        builder.Property(t => t.EarlierBestLapTimeMs).HasColumnName("earlier_best_lap_time_ms");
        builder.PrimitiveCollection(t => t.EarlierBestSectorTimesMs).HasColumnName("earlier_best_sector_times_ms");
        builder.Property(t => t.FirstSeenAtUtc).HasColumnName("first_seen_at_utc");
        builder.Property(t => t.StartedAgain).HasColumnName("started_again");

        builder.HasKey(TimingRepository.SessionId, nameof(SessionEntry.EntryNumber));
        builder.HasOne<Driver>().WithMany().HasForeignKey(t => t.DriverId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Session>().WithMany().HasForeignKey(TimingRepository.SessionId).OnDelete(DeleteBehavior.Restrict);
    }
}
