using ImageCompressor.EntityFramework.Models;
using Microsoft.EntityFrameworkCore;

namespace ImageCompressor.EntityFramework;

public class ApplicationContext(DbContextOptions<ApplicationContext> options): DbContext(options)
{
    public DbSet<User> Users { set; get; }
    public DbSet<ProcessedImage> ProcessedImages { set; get; }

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

        modelBuilder.Entity<User>()
            .HasIndex(u => u.Username)
            .IsUnique();
    }
}