namespace BugBeading.TrainingData
{
    public class LiveProductObservation
    {
        public int ProductId { get; set; }

        public string ProductName { get; set; } = string.Empty;

        public string? ProductType { get; set; }

        public DateTime ObservationStartUtc { get; set; }

        public DateTime ObservationEndUtc { get; set; }

        //Features used by learner
        public float TotalHovers { get; set; }

        public float TitleHovers { get; set; }

        public float ImageHovers { get; set; }

        public float TotalClicks { get; set; }

        public float ImageClicks { get; set; }

        public float TotalHoverDuration { get; set; }

        public float AverageHoverDuration { get; set; }

        public float UniquePages { get; set; }

        //Additional observational info
        public int ProductClicks { get; set; }
    }
}