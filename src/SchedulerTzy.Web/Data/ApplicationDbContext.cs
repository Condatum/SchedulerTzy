using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SchedulerTzy.Web.Data.Entities;

namespace SchedulerTzy.Web.Data;

/// <summary>
/// Entity Framework Core database context for SchedulerTzy channels, video library, schedules, Data Protection keys, and Identity users.
/// </summary>
public class ApplicationDbContext : IdentityDbContext<ApplicationUser>, IDataProtectionKeyContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Channel> Channels => Set<Channel>();

    public DbSet<VideoItem> VideoItems => Set<VideoItem>();

    public DbSet<ScheduleSlot> ScheduleSlots => Set<ScheduleSlot>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Channel>(entity =>
        {
            entity.HasIndex(c => c.Slug).IsUnique();
            entity.Property(c => c.Slug).HasMaxLength(80).IsRequired();

            entity.HasIndex(c => c.ChannelNumber).IsUnique();

            entity.Property(c => c.Name).HasMaxLength(100).IsRequired();
            entity.Property(c => c.TimeZoneId).HasMaxLength(64).IsRequired();
            entity.Property(c => c.Category).HasMaxLength(40).IsRequired();

            entity.HasOne(c => c.Owner)
                .WithMany(u => u.Channels)
                .HasForeignKey(c => c.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<VideoItem>(entity =>
        {
            entity.HasIndex(v => new { v.OwnerId, v.YouTubeVideoId }).IsUnique();
            entity.Property(v => v.YouTubeVideoId).HasMaxLength(32).IsRequired();
            entity.Property(v => v.Title).HasMaxLength(250).IsRequired();
            entity.Property(v => v.Author).HasMaxLength(150).IsRequired();
            entity.Property(v => v.ThumbnailUrl).HasMaxLength(500).IsRequired();

            entity.HasOne(v => v.Owner)
                .WithMany()
                .HasForeignKey(v => v.OwnerId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ScheduleSlot>(entity =>
        {
            entity.HasOne(s => s.Channel)
                .WithMany(c => c.Slots)
                .HasForeignKey(s => s.ChannelId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(s => s.VideoItem)
                .WithMany(v => v.Slots)
                .HasForeignKey(s => s.VideoItemId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(s => new { s.ChannelId, s.StartSecondOfDay });
        });
    }
}
