using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RaceIntelligence.Identity.Entities;

namespace RaceIntelligence.Identity.Configurations;

/// <summary>ASP.NET Core Identity's tables, renamed to match the others. Only the first is used.</summary>
public sealed class AdminConfiguration :
    IEntityTypeConfiguration<Admin>,
    IEntityTypeConfiguration<IdentityUserClaim<Guid>>,
    IEntityTypeConfiguration<IdentityUserLogin<Guid>>,
    IEntityTypeConfiguration<IdentityUserToken<Guid>>
{
    public void Configure(EntityTypeBuilder<Admin> builder)
    {
        builder.ToTable("admin");

        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.UserName).HasColumnName("user_name").IsRequired();
        builder.Property(a => a.NormalizedUserName).HasColumnName("normalized_user_name").IsRequired();
        builder.Property(a => a.Email).HasColumnName("email");
        builder.Property(a => a.NormalizedEmail).HasColumnName("normalized_email");
        builder.Property(a => a.EmailConfirmed).HasColumnName("email_confirmed");
        builder.Property(a => a.PasswordHash).HasColumnName("password_hash").IsRequired();
        builder.Property(a => a.SecurityStamp).HasColumnName("security_stamp");
        builder.Property(a => a.ConcurrencyStamp).HasColumnName("concurrency_stamp");
        builder.Property(a => a.PhoneNumber).HasColumnName("phone_number");
        builder.Property(a => a.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
        builder.Property(a => a.TwoFactorEnabled).HasColumnName("two_factor_enabled");
        builder.Property(a => a.LockoutEnd).HasColumnName("lockout_end");
        builder.Property(a => a.LockoutEnabled).HasColumnName("lockout_enabled");
        builder.Property(a => a.AccessFailedCount).HasColumnName("access_failed_count");

        builder.HasIndex(a => a.NormalizedUserName).HasDatabaseName("ix_admin_normalized_user_name");
        builder.HasIndex(a => a.NormalizedEmail).HasDatabaseName("ix_admin_normalized_email");
    }

    public void Configure(EntityTypeBuilder<IdentityUserClaim<Guid>> builder)
    {
        builder.ToTable("admin_claim");

        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.UserId).HasColumnName("admin_id");
        builder.Property(c => c.ClaimType).HasColumnName("claim_type");
        builder.Property(c => c.ClaimValue).HasColumnName("claim_value");
    }

    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder)
    {
        builder.ToTable("admin_login");

        builder.Property(l => l.LoginProvider).HasColumnName("login_provider");
        builder.Property(l => l.ProviderKey).HasColumnName("provider_key");
        builder.Property(l => l.ProviderDisplayName).HasColumnName("provider_display_name");
        builder.Property(l => l.UserId).HasColumnName("admin_id");
    }

    public void Configure(EntityTypeBuilder<IdentityUserToken<Guid>> builder)
    {
        builder.ToTable("admin_token");

        builder.Property(t => t.UserId).HasColumnName("admin_id");
        builder.Property(t => t.LoginProvider).HasColumnName("login_provider");
        builder.Property(t => t.Name).HasColumnName("name");
        builder.Property(t => t.Value).HasColumnName("value");
    }
}
