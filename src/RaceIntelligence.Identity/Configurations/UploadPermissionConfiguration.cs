using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Configurations;

public sealed class UploadPermissionConfiguration : IEntityTypeConfiguration<UploadPermission>
{
    public void Configure(EntityTypeBuilder<UploadPermission> builder)
    {
        builder.ToTable("upload_permission");

        builder.HasKey(u => new { u.PersonId, u.SimKey });
        builder.Property(u => u.PersonId).HasColumnName("person_id");
        builder.Property(u => u.SimKey).HasColumnName("sim_key");
        builder.Property(u => u.CreatedAt).HasColumnName("created_at");
    }
}
