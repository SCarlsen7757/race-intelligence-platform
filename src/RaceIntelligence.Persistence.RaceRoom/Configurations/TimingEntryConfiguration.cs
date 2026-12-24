using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class TimingEntryConfiguration : IEntityTypeConfiguration<TimingEntry>
{
    public void Configure(EntityTypeBuilder<TimingEntry> builder)
    {
        builder.ToTable("timing_entries");

        builder.Property<Guid>(TimingRepository.RecordingId).HasColumnName("session_id");
        builder.Property(t => t.EntryNumber).HasColumnName("entry_number");
        builder.Property(t => t.IsLocal).HasColumnName("is_local");
        builder.Property(t => t.DisplayName).HasColumnName("display_name");
        builder.Property(t => t.CarNumber).HasColumnName("car_number");
        builder.Property(t => t.SimCarId).HasColumnName("sim_car_id");
        builder.Property(t => t.SimCarClassId).HasColumnName("sim_car_class_id");
        builder.Property(t => t.SimManufacturerId).HasColumnName("sim_manufacturer_id");

        builder.HasKey(TimingRepository.RecordingId, nameof(TimingEntry.EntryNumber));
        builder.HasOne<Session>().WithMany().HasForeignKey(TimingRepository.RecordingId).OnDelete(DeleteBehavior.Restrict);
    }
}
