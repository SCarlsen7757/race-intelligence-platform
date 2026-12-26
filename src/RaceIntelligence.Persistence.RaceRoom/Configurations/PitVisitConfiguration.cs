using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Configurations;

public sealed class PitVisitConfiguration : IEntityTypeConfiguration<PitVisit>
{
    public void Configure(EntityTypeBuilder<PitVisit> builder)
    {
        builder.ToTable("pit_visits");

        builder.Property<Guid>(TimingRepository.SessionId).HasColumnName("session_id");
        builder.Property(p => p.EntryNumber).HasColumnName("entry_number");
        builder.Property(p => p.EnteredAtUtc).HasColumnName("entered_at_utc");
        builder.Property(p => p.InLap).HasColumnName("in_lap");
        builder.Property(p => p.OutLap).HasColumnName("out_lap");
        builder.Property(p => p.Seconds).HasColumnName("seconds");
        builder.Property(p => p.Stopped).HasColumnName("stopped");

        builder.HasKey(TimingRepository.SessionId, nameof(PitVisit.EntryNumber), nameof(PitVisit.EnteredAtUtc));
        builder.HasOne<SessionEntry>().WithMany()
            .HasForeignKey(TimingRepository.SessionId, nameof(PitVisit.EntryNumber))
            .OnDelete(DeleteBehavior.Restrict);
    }
}
