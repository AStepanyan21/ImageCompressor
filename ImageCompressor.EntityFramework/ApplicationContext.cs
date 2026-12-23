using ImageCompressor.EntityFramework.Models;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.EntityFramework;

public class ApplicationContext(DbContextOptions<ApplicationContext> options): DbContext(options)
{
    public DbSet<User> Users { set; get; }
    public DbSet<ProcessedImage> ProcessedImages { set; get; }
    public DbSet<ProcessedVideo> ProcessedVideos { set; get; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProcessedImage>()
            .HasOne(p => p.User)
            .WithMany(d => d.ProcessedImages)
            .HasForeignKey(u => u.UserId);
        
        modelBuilder.Entity<ProcessedImage>()
            .Property(p => p.Status)
            .HasConversion<string>()
            .HasMaxLength(16);

        modelBuilder.Entity<ProcessedImage>()
            .Property(p => p.Operation)
            .HasConversion<string>()
            .HasMaxLength(16);

        modelBuilder.Entity<ProcessedVideo>()
            .HasOne(v => v.User)
            .WithMany()
            .HasForeignKey(v => v.UserId);

        modelBuilder.Entity<ProcessedVideo>()
            .Property(v => v.Status)
            .HasConversion<string>()
            .HasMaxLength(16);

        modelBuilder.Entity<User>()
            .HasIndex(u => u.Username)
            .IsUnique();

        // MassTransit transactional outbox: messages are stored in the same transaction as the data changes
        // and delivered to RabbitMQ afterwards (see OutboxExtensions).
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}