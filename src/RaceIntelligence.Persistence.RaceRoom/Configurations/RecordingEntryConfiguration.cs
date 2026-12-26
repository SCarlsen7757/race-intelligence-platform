using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class RecordingEntryConfiguration : IEntityTypeConfiguration<RecordingEntry>
{
    public void Configure(EntityTypeBuilder<RecordingEntry> builder)
    {
        builder.ToTable("recording_entries");

        builder.HasKey(e => new { e.RecordingId, e.RecordedNumber });
        builder.Property(e => e.RecordingId).HasColumnName("recording_id");
        builder.Property(e => e.RecordedNumber).HasColumnName("recorded_number").ValueGeneratedNever();
        builder.Property(e => e.SessionId).HasColumnName("session_id");
        builder.Property(e => e.EntryNumber).HasColumnName("entry_number");

        builder.HasOne<Recording>().WithMany().HasForeignKey(e => e.RecordingId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SessionEntry>().WithMany()
            .HasForeignKey(nameof(RecordingEntry.SessionId), nameof(RecordingEntry.EntryNumber))
            .OnDelete(DeleteBehavior.Restrict);
    }
}
