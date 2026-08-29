using backend.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

public sealed class UploadJobConfiguration : IEntityTypeConfiguration<UploadJob>
{
    public void Configure(EntityTypeBuilder<UploadJob> b)
    {
        b.ToTable("upload_jobs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();

        b.Property(x => x.Status).HasConversion<int>();
        b.Property(x => x.OriginalFileName).HasMaxLength(512).IsRequired();
        b.Property(x => x.MimeType).HasMaxLength(255).IsRequired();
        b.Property(x => x.SrcPath).HasMaxLength(1024);
        b.Property(x => x.EncPath).HasMaxLength(1024);
        b.Property(x => x.GcsObjectName).HasMaxLength(1024);
        b.Property(x => x.GcsSessionUri).HasMaxLength(2048);
        b.Property(x => x.LastError).HasMaxLength(4000);

        b.HasIndex(x => x.BatchId);
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.UserId);

        b.HasOne(x => x.MetaData)
            .WithMany()
            .HasForeignKey(x => x.MetaDataId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
