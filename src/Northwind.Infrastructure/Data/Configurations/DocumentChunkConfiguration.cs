using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Northwind.Infrastructure.AI.Knowledge;

namespace Northwind.Infrastructure.Data.Configurations;

// Maps policy sections and their vectors to SQL Server.
internal sealed class DocumentChunkConfiguration : IEntityTypeConfiguration<DocumentChunk>
{
    public void Configure(EntityTypeBuilder<DocumentChunk> builder)
    {
        builder.ToTable("DocumentChunks", "knowledge");
        builder.HasKey(chunk => new { chunk.DocumentId, chunk.Position });
        builder.Property(chunk => chunk.DocumentId).HasMaxLength(255);
        builder.Property(chunk => chunk.Embedding).HasColumnType($"vector({DocumentChunk.Dimensions})");
    }
}
