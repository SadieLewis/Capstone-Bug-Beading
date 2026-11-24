using System;
using System.ComponentModel.DataAnnotations;

namespace BugBeading.Models
{
    //receives information from JavaScript and validates before saving in db
    public class UserInteractionRequest
    {
        [Required]
        [StringLength(50)]
        public string InteractionType { get; set; } = string.Empty;

        [Required]
        [StringLength(100)]
        public string ElementType { get; set; } = string.Empty;

        public int? ProductId { get; set; }

        [Range(0, 40000)]
        public int DurationMilliseconds { get; set; }

        [Required]
        [StringLength(200)]
        public string Page { get; set; } = string.Empty;

        [Required]
        public DateTimeOffset Timestamp { get; set; }
    }
}