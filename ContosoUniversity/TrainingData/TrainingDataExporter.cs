using System.Text.Json;
using BugBeading.Data;
using BugBeading.Models;
using Microsoft.EntityFrameworkCore;

namespace BugBeading.TrainingData
{
    //creates training data in json and current record of products + imports predictions
    public class TrainingDataExporter
    {
        private readonly TrainingDataBuilder _builder;
        private readonly InventoryContext _context;
        private readonly IWebHostEnvironment _environment;

        public TrainingDataExporter(
            TrainingDataBuilder builder,
            InventoryContext context,
            IWebHostEnvironment environment)
        {
            _builder = builder;
            _context = context;
            _environment = environment;
        }

        public async Task<string> ExportTrainingDataAsync(DateTime historyStartUtc, DateTime historyEndUtc, int periodDays = 7, CancellationToken cancellationToken = default)
        {
            var trainingExamples =
                await _builder.BuildTrainingDataAsync(
                    historyStartUtc,
                    historyEndUtc,
                    periodDays,
                    cancellationToken);
            var outputDirectory = Path.Combine(
                _environment.ContentRootPath,
                "SupervisedLearner",
                "node-training"
            );
            Directory.CreateDirectory(outputDirectory);
            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true
            };
            //Export training examples
            var trainingDataPath = Path.Combine(
                outputDirectory,
                "training-data.json"
            );
            var trainingJson = JsonSerializer.Serialize(
                trainingExamples,
                options
            );
            await File.WriteAllTextAsync(
                trainingDataPath,
                trainingJson,
                cancellationToken
            );
            var products = await _context.Products
                .AsNoTracking()
                .OrderBy(p => p.ID)
                .Select(p => new
                {
                    ProductId = p.ID,
                    p.Name,
                    p.ProductType,
                    p.DateAdded,
                    p.Description,
                    p.Price,
                    p.ImageUrl,
                    p.IsBestSeller,
                    p.IsOnSale
                })
                .ToListAsync(cancellationToken);
            //Export current product catalog
            var productCatalogPath = Path.Combine(
                outputDirectory,
                "products.json"
            );
            var productJson = JsonSerializer.Serialize(
                products,
                options
            );
            await File.WriteAllTextAsync(
                productCatalogPath,
                productJson,
                cancellationToken
            );
            return trainingDataPath;
        }
        public async Task<string> ExportProductObservationsAsync(CancellationToken cancellationToken = default)
        {
            //Define the observation period
            var observationEndUtc = DateTime.UtcNow;
            var observationStartUtc = observationEndUtc.AddDays(-7);
            //Retrieve current products
            var products = await _context.Products
                .AsNoTracking()
                .OrderBy(p => p.ID)
                .ToListAsync(cancellationToken);
            //Retrieve product interactions from last seven days
            var interactions = await _context.UserInteractions
                .AsNoTracking()
                .Where(x =>
                    x.ProductId.HasValue &&
                    x.TimestampUtc >= observationStartUtc &&
                    x.TimestampUtc <= observationEndUtc)
                .ToListAsync(cancellationToken);
            var observations = new List<LiveProductObservation>();
            foreach (var product in products)
            {
                //Don't count activity from before a product existed
                var productObservationStart =
                    product.DateAdded > observationStartUtc
                        ? product.DateAdded
                        : observationStartUtc;
                var productRecords = interactions
                    .Where(x =>
                        x.ProductId == product.ID &&
                        x.TimestampUtc >= productObservationStart)
                    .ToList();
                //All 3 hover types
                var hoverRecords = productRecords
                    .Where(x =>
                        x.InteractionType == "hover" ||
                        x.InteractionType == "image_hover" ||
                        x.InteractionType == "title_hover")
                    .ToList();
                var totalHoverDuration = hoverRecords.Sum(x => x.DurationMilliseconds);
                var totalHovers = hoverRecords.Count;
                var observation = new LiveProductObservation
                {
                    ProductId = product.ID,
                    ProductName = product.Name,
                    ProductType = product.ProductType,
                    ObservationStartUtc = productObservationStart,
                    ObservationEndUtc = observationEndUtc,
                    TotalHovers = totalHovers,
                    TitleHovers = productRecords.Count(x => x.InteractionType == "title_hover"),
                    ImageHovers = productRecords.Count(x => x.InteractionType == "image_hover"),
                    TotalClicks = productRecords.Count(x => x.InteractionType == "click"),
                    ImageClicks = productRecords.Count(x => x.InteractionType == "image_click"),
                    TotalHoverDuration = totalHoverDuration,
                    AverageHoverDuration = totalHovers == 0 ? 0 : (float)totalHoverDuration / totalHovers,
                    UniquePages = productRecords.Select(x => x.Page).Distinct().Count(),
                    ProductClicks = productRecords.Count(x => x.InteractionType == "product_click")
                };
                observations.Add(observation);
            }
            //Save observations
            var outputDirectory = Path.Combine(
                _environment.ContentRootPath,
                "SupervisedLearner",
                "node-training"
            );
            Directory.CreateDirectory(outputDirectory);
            var outputPath = Path.Combine(
                outputDirectory,
                "product-observations.json"
            );
            var options = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true
            };
            var json = JsonSerializer.Serialize(
                observations,
                options
            );
            await File.WriteAllTextAsync(
                outputPath,
                json,
                cancellationToken
            );
            return outputPath;
        }
        //Import Predictions
        public async Task<int> ImportPredictionsAsync(CancellationToken cancellationToken = default)
        {
            var filePath = Path.Combine(
                _environment.ContentRootPath,
                "SupervisedLearner",
                "node-training",
                "predictions.json"
            );
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException(
                    "predictions.json was not found. Run predict.js first."
                );
            }
            var json = await File.ReadAllTextAsync(
                filePath,
                cancellationToken
            );
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };
            var predictions =
                JsonSerializer.Deserialize<List<ProductEngagementPrediction>>(
                    json,
                    options
                );
            if (predictions == null || predictions.Count == 0)
            {
                throw new InvalidOperationException(
                    "No predictions were found in predictions.json."
                );
            }
            var productIds = predictions
                .Select(p => p.ProductId)
                .Distinct()
                .ToList();
            var existingProducts = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.ID))
                .Select(p => new { p.ID, p.Name })
                .ToDictionaryAsync(p => p.ID, cancellationToken);
            var importedCount = 0;
            foreach (var prediction in predictions)
            {
                if (!existingProducts.TryGetValue(
                    prediction.ProductId, out var product))
                {
                    throw new InvalidOperationException(
                        $"Product {prediction.ProductId} does not exist."
                    );
                }
                if (!float.IsFinite(prediction.EngagementScore) ||
                    prediction.EngagementScore < 0 ||
                    prediction.EngagementScore > 1)
                {
                    throw new InvalidOperationException(
                        $"Invalid engagement score for product {prediction.ProductId}."
                    );
                }
                if (prediction.PredictionDateUtc == default ||
                    prediction.ObservationStartUtc == default ||
                    prediction.ObservationEndUtc == default ||
                    prediction.ObservationStartUtc > prediction.ObservationEndUtc ||
                    string.IsNullOrWhiteSpace(prediction.ModelVersion) ||
                    prediction.ModelVersion.Length > 100 ||
                    string.IsNullOrWhiteSpace(prediction.TrainingDataType) ||
                    prediction.TrainingDataType.Length > 20)
                {
                    throw new InvalidOperationException(
                        $"Invalid prediction data for product {prediction.ProductId}."
                    );
                }
                //Avoid importing the same prediction again
                var alreadyExists = await _context.ProductEngagementPredictions
                    .AnyAsync(p =>
                        p.ProductId == prediction.ProductId &&
                        p.PredictionDateUtc == prediction.PredictionDateUtc &&
                        p.ModelVersion == prediction.ModelVersion,
                        cancellationToken);
                if (alreadyExists)
                {
                    continue;
                }
                prediction.ID = 0;
                prediction.ProductName = product.Name;
                _context.ProductEngagementPredictions.Add(prediction);
                importedCount++;
            }
            await _context.SaveChangesAsync(cancellationToken);
            return importedCount;
        }
    }
}