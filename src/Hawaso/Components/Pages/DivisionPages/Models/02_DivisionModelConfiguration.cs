using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Hawaso.Components.Pages.DivisionPages.Models
{
    public class DivisionModelConfiguration : IEntityTypeConfiguration<DivisionModel>
    {
        public void Configure(EntityTypeBuilder<DivisionModel> builder)
        {
            builder.ToTable("Divisions")
                   .HasKey(dm => dm.Id);

            builder.Property(dm => dm.Id)
                   .ValueGeneratedOnAdd();

            builder.Property(dm => dm.CreatedAt)
                   .HasDefaultValueSql("SYSDATETIMEOFFSET()");

            builder.Property(dm => dm.Name)
                   .HasMaxLength(255);
        }
    }
}
