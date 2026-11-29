using System.ComponentModel.DataAnnotations;

namespace BugBeading.Models
{
    //By making this, the predictions will get stored between website runs instead of disappearing
    public class ProductEngagementPrediction
    {
        [Key]
        public int ID { get; set; }

        // Identifies the product in the Products table.
        public int ProductId { get; set; }

        // Preserves the name at the time of prediction.
        [Required]
        [StringLength(25)]
        public string ProductName { get; set; } = string.Empty;

        // When the prediction was generated.
        public DateTime PredictionDateUtc { get; set; }

        // The observation period used to generate the prediction.
        public DateTime ObservationStartUtc { get; set; }
        public DateTime ObservationEndUtc { get; set; }

        // TensorFlow.js output from the sigmoid layer.
        [Range(0, 1)]
        public float EngagementScore { get; set; }

        public bool PredictedHighEngagement { get; set; }

        // Identifies which saved model generated the prediction.
        [Required]
        [StringLength(100)]
        public string ModelVersion { get; set; } = string.Empty;

        // Distinguishes synthetic testing from real visitor data.
        [Required]
        [StringLength(20)]
        public string TrainingDataType { get; set; } = "Synthetic";
    }
}