using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Converters;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class RecordingConfiguration : IEntityTypeConfiguration<Recording>
{
    public void Configure(EntityTypeBuilder<Recording> builder)
    {
        builder.ToTable("recordings");

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(r => r.SessionId).HasColumnName("session_id").IsRequired();
        builder.Property(r => r.EntryNumber).HasColumnName("entry_number").IsRequired();
        builder.Property(r => r.ClockAhead).HasColumnName("clock_ahead").HasColumnType("interval").IsRequired();
        builder.Property(r => r.LastSnapshotNumber).HasColumnName("last_snapshot_number");

        builder.Property(r => r.GameVersionId).HasColumnName("game_version_id").IsRequired();
        builder.Property(r => r.DriverId).HasColumnName("driver_id");
        builder.Property(r => r.PlayerName).HasColumnName("player_name");
        builder.Property(r => r.UploaderId).HasColumnName("uploader_id").IsRequired();
        builder.Property(r => r.DriverMismatch).HasColumnName("driver_mismatch").IsRequired();
        builder.Property(r => r.CarId).HasColumnName("car_id");
        builder.Property(r => r.SimCarId).HasColumnName("sim_car_id");
        builder.Property(r => r.SimCarClassId).HasColumnName("sim_car_class_id");
        builder.Property(r => r.SimManufacturerId).HasColumnName("sim_manufacturer_id");

        builder.Property(r => r.Capabilities)
            .HasColumnName("capabilities")
            .HasConversion(SimCapabilitiesConverter.Converter)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(r => r.SchemaVersion).HasColumnName("schema_version").IsRequired();

        builder.Property(r => r.Details)
            .HasColumnName("details")
            .HasConversion(JsonElementConverter.Converter, JsonElementConverter.Comparer)
            .HasColumnType("jsonb");

        builder.Property(r => r.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(r => r.EndedAt).HasColumnName("ended_at");

        builder.HasIndex(r => r.GameVersionId).HasDatabaseName("ix_recordings_game_version");

        builder.HasOne<SessionEntry>().WithMany()
            .HasForeignKey(nameof(Recording.SessionId), nameof(Recording.EntryNumber))
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(r => r.Laps)
            .WithOne(l => l.Recording)
            .HasForeignKey(l => l.RecordingId)
            .OnDelete(DeleteBehavior.Restrict);

        // The telemetry foreign key is declared from the sample's own side: the sample is RaceRoom's
        // type in RaceRoom's assembly, and this entity is shared.
    }
}
