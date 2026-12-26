using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(s => s.TrackLayoutId).HasColumnName("track_layout_id");
        builder.Property(s => s.LayoutLengthMeters).HasColumnName("layout_length_meters").HasColumnType("double precision");

        // Stored as smallint, not a native Postgres enum: see TelemetrySample entity remarks.
        builder.Property(s => s.SessionType)
            .HasColumnName("session_type")
            .HasConversion(CheckedSmallIntConverter.SessionTypeConverter)
            .HasColumnType("smallint")
            .IsRequired();

        builder.Property(s => s.Iteration).HasColumnName("iteration");

        // RaceRoom's raw rate codes, copied out of the details so sessions can be selected by them.
        // Narrowed with a check, because a silent wrap could turn a bad code into -1, "not available".
        builder.Property(s => s.FuelUsageRate)
            .HasColumnName("fuel_usage_rate")
            .HasConversion(CheckedSmallIntConverter.Converter)
            .HasColumnType("smallint");

        builder.Property(s => s.TyreWearRate)
            .HasColumnName("tyre_wear_rate")
            .HasConversion(CheckedSmallIntConverter.Converter)
            .HasColumnType("smallint");

        builder.Property(s => s.StartedAt).HasColumnName("started_at").IsRequired();

        builder.HasOne(s => s.TrackLayout).WithMany().HasForeignKey(s => s.TrackLayoutId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(s => s.Recordings)
            .WithOne(r => r.Session)
            .HasForeignKey(r => r.SessionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
