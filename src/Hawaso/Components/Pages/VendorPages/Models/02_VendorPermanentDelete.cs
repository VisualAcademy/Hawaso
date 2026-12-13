using System.ComponentModel.DataAnnotations;

namespace Hawaso.Components.Pages.VendorPages.Models
{
    public class VendorPermanentDelete
    {
        [Key]
        public long ID { get; set; }

        [Required]
        public bool Active { get; set; } = true;

        [Required]
        public string Name { get; set; } = string.Empty;
    }
}