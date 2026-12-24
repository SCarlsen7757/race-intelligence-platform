using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.Core.Converters;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    // RaceRoom's columns on a shared entity. They exist only in this simulator's model, which is why
    // they are named here rather than being properties of Session.
    internal const string FuelUsageRate = nameof(FuelUsageRate);
    internal const string TyreWearRate = nameof(TyreWearRate);

    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(s => s.GameVersionId).HasColumnName("game_version_id").IsRequired();
        builder.Property(s => s.DriverId).HasColumnName("driver_id");
        builder.Property(s => s.PlayerName).HasColumnName("player_name");
        builder.Property(s => s.UploaderId).HasColumnName("uploader_id").IsRequired();
        builder.Property(s => s.DriverMismatch).HasColumnName("driver_mismatch").IsRequired();
        builder.Property(s => s.TrackLayoutId).HasColumnName("track_layout_id");
        builder.Property(s => s.CarId).HasColumnName("car_id");
        builder.Property(s => s.SimCarId).HasColumnName("sim_car_id");
        builder.Property(s => s.SimCarClassId).HasColumnName("sim_car_class_id");
        builder.Property(s => s.SimManufacturerId).HasColumnName("sim_manufacturer_id");

        // Stored as smallint, not a native Postgres enum: see TelemetrySample entity remarks.
        builder.Property(s => s.SessionType)
            .HasColumnName("session_type")
            .HasConversion(CheckedSmallIntConverter.SessionTypeConverter)
            .HasColumnType("smallint")
            .IsRequired();

        // RaceRoom's raw rate codes, copied out of the details so sessions can be selected by them.
        // Narrowed with a check, because a silent wrap could turn a bad code into -1, "not available".
        builder.Property<int?>(FuelUsageRate)
            .HasColumnName("fuel_usage_rate")
            .HasConversion(CheckedSmallIntConverter.Converter)
            .HasColumnType("smallint");

        builder.Property<int?>(TyreWearRate)
            .HasColumnName("tyre_wear_rate")
            .HasConversion(CheckedSmallIntConverter.Converter)
            .HasColumnType("smallint");

        builder.Property(s => s.Capabilities)
            .HasColumnName("capabilities")
            .HasConversion(SimCapabilitiesConverter.Converter)
            .HasColumnType("bigint")
            .IsRequired();

        builder.Property(s => s.SchemaVersion).HasColumnName("schema_version").IsRequired();

        builder.Property(s => s.Details)
            .HasColumnName("details")
            .HasConversion(JsonElementConverter.Converter, JsonElementConverter.Comparer)
            .HasColumnType("jsonb");

        builder.Property(s => s.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(s => s.EndedAt).HasColumnName("ended_at");

        builder.HasIndex(s => s.GameVersionId).HasDatabaseName("ix_sessions_game_version");

        // The shape of every "compare driver A against driver B under the same rules" query:
        // a driver's sessions narrowed to one wear/fuel rate combination.
        builder.HasIndex(nameof(Session.DriverId), TyreWearRate, FuelUsageRate)
            .HasDatabaseName("ix_sessions_driver_wear_rates");

        builder.HasMany(s => s.Laps)
            .WithOne(l => l.Session)
            .HasForeignKey(l => l.RecordingId)
            .OnDelete(DeleteBehavior.Restrict);

        // The telemetry foreign key is declared from the sample's own side: the sample is RaceRoom's
        // type in RaceRoom's assembly now, and this entity is shared.
    }
}
