using backend.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

public sealed class MetaDataConfiguration : IEntityTypeConfiguration<MetaData>
{
    public void Configure(EntityTypeBuilder<MetaData> b)
    {
        b.ToTable("meta_data");
        b.HasKey(x => x.Id);

        b.Property(x => x.WrapKey).IsRequired();
        b.Property(x => x.FileNameOriginal).HasMaxLength(512).IsRequired();
        b.Property(x => x.FileNameStored).HasMaxLength(512).IsRequired();
        b.Property(x => x.MimeType).HasMaxLength(255).IsRequired();
        b.Property(x => x.FileSize);
        b.Property(x => x.StorageUrl).HasMaxLength(1024).IsRequired();
        b.Property(x => x.FileHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.KeyId).HasMaxLength(128).IsRequired();
        b.Property(x => x.EncryptionAlgo).HasMaxLength(32).IsRequired();
        b.Property(x => x.WrapAlgo).HasMaxLength(32).IsRequired();

        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.CreatedDate);
    }
}
