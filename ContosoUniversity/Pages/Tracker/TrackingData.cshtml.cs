using BugBeading.Data;
using BugBeading.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BugBeading.TrainingData;

namespace BugBeading.Pages;

[Authorize(Roles = "Admin")]
public class TrackingDataModel : PageModel
{
    private readonly InventoryContext _context;
    private readonly TrainingDataExporter _exporter;

    public TrackingDataModel(InventoryContext context, TrainingDataExporter exporter)
    {
        _context = context;
        _exporter = exporter;
    }

    //Original interaction records
    public List<UserInteraction> Interactions { get; private set; }
        = new();

    //Product observational data
    public List<ProductObservationRow> Observations { get; private set; }
        = new();

    //Latest prediction for each current product
    public List<ProductPredictionRow> ProductPredictions { get; private set; }
        = new();

    public DateTime ObservationPeriodStartUtc { get; private set; }
    public DateTime ObservationPeriodEndUtc { get; private set; }

    //Existing summary calculations
    public int TotalInteractions => Interactions.Count;

    public int TotalHovers =>
        Interactions.Count(x =>
            x.InteractionType.Contains(
                "hover",
                StringComparison.OrdinalIgnoreCase));

    public int TotalClicks =>
        Interactions.Count(x =>
            x.InteractionType.Contains(
                "click",
                StringComparison.OrdinalIgnoreCase));

    public int TotalPageTime =>
        Interactions
            .Where(x => x.InteractionType == "page_duration")
            .Sum(x => x.DurationMilliseconds);

    public async Task<IActionResult> OnPostImportPredictionsAsync(
    CancellationToken cancellationToken)
    {
        try
        {
            var importedCount = await _exporter.ImportPredictionsAsync(cancellationToken);
            TempData["PredictionImportMessage"] = $"{importedCount} predictions imported successfully.";
        }
        catch (Exception ex) when (
            ex is FileNotFoundException ||
            ex is InvalidOperationException)
        {
            TempData["PredictionImportMessage"] = ex.Message;
        }
        return RedirectToPage();
    }
    public async Task OnGetAsync()
    {
        //Define current observation window
        ObservationPeriodEndUtc = DateTime.UtcNow;
        ObservationPeriodStartUtc = ObservationPeriodEndUtc.AddDays(-7);

        //Keep original interaction summary data
        Interactions = await _context.UserInteractions
            .AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .ToListAsync();

        //Retrieve all current products
        var products = await _context.Products
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync();

        //Retrieve product related interactions from last seven days (for predictive)
        var recentInteractions = await _context.UserInteractions
            .AsNoTracking()
            .Where(x =>
                x.ProductId.HasValue &&
                x.TimestampUtc >= ObservationPeriodStartUtc &&
                x.TimestampUtc <= ObservationPeriodEndUtc)
            .ToListAsync();

        //Build observational data for every current product
        Observations = products.Select(product =>
        {
            //Don't count activity from before the product existed
            var productObservationStart =
                product.DateAdded > ObservationPeriodStartUtc
                    ? product.DateAdded
                    : ObservationPeriodStartUtc;
            var productRecords = recentInteractions
                .Where(x =>
                    x.ProductId == product.ID &&
                    x.TimestampUtc >= productObservationStart)
                .ToList();
            var hoverRecords = productRecords
                .Where(x =>
                    x.InteractionType == "hover" ||
                    x.InteractionType == "image_hover" ||
                    x.InteractionType == "title_hover")
                .ToList();
            return new ProductObservationRow
            {
                ProductId = product.ID,
                ProductName = product.Name,
                ProductType = product.ProductType,
                ObservationStartUtc = productObservationStart,
                TotalHovers = hoverRecords.Count,
                TitleHovers = productRecords.Count(x => x.InteractionType == "title_hover"),
                ImageHovers = productRecords.Count(x => x.InteractionType == "image_hover"),
                TotalClicks = productRecords.Count(x => x.InteractionType == "click"),
                ProductClicks = productRecords.Count(x => x.InteractionType == "product_click"),
                ImageClicks = productRecords.Count(x => x.InteractionType == "image_click"),
                TotalHoverDuration = hoverRecords.Sum(x => x.DurationMilliseconds),
                AverageHoverDuration = hoverRecords.Count == 0 ? 0 : hoverRecords.Average(x => x.DurationMilliseconds),
                UniquePages = productRecords.Select(x => x.Page).Distinct().Count(),
                LastInteractionUtc = productRecords.Select(x => (DateTime?)x.TimestampUtc).Max()
            };
        }).ToList();
        //Get saved predictions
        var predictions = await _context.ProductEngagementPredictions
            .AsNoTracking()
            .OrderByDescending(x => x.PredictionDateUtc)
            .ThenByDescending(x => x.ID)
            .ToListAsync();

        //Keep only the newest predictions for each product
        var latestPredictions = predictions
            .GroupBy(x => x.ProductId)
            .ToDictionary(
                group => group.Key,
                group => group.First()
            );

        //Display every current product even without prediction
        ProductPredictions = products.Select(product =>
        {
            latestPredictions.TryGetValue(
                product.ID,
                out var prediction
            );
            return new ProductPredictionRow
            {
                ProductId = product.ID,
                ProductName = product.Name,
                ProductType = product.ProductType,
                LatestPrediction = prediction
            };
        }).ToList();
    }
}

//Observational data displayed in the first table
public class ProductObservationRow
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductType { get; set; }
    public DateTime ObservationStartUtc { get; set; }
    public int TotalHovers { get; set; }
    public int TitleHovers { get; set; }
    public int ImageHovers { get; set; }
    public int TotalClicks { get; set; }
    public int ProductClicks { get; set; }
    public int ImageClicks { get; set; }
    public int TotalHoverDuration { get; set; }
    public double AverageHoverDuration { get; set; }
    public int UniquePages { get; set; }
    public DateTime? LastInteractionUtc { get; set; }
}

//Predictive data displayed in the second table
public class ProductPredictionRow
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductType { get; set; }

    public ProductEngagementPrediction? LatestPrediction { get; set; }
}