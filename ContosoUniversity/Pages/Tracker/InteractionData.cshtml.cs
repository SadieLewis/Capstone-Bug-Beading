using BugBeading.Data;
using BugBeading.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BugBeading.TrainingData;
using System.Diagnostics;
using System.Text.Json;

namespace BugBeading.Pages;

//Switch to REAL data from synthetic
[Authorize(Roles = "Admin")]
public class InteractionDataModel : PageModel
{
    private readonly InventoryContext _context;
    private readonly TrainingDataExporter _exporter;
    private readonly IWebHostEnvironment _environment;
    

    public InteractionDataModel(InventoryContext context, TrainingDataExporter exporter, IWebHostEnvironment environment)
    {
        _context = context;
        _exporter = exporter;
        _environment = environment;
    }

    public int TotalInteractions { get; private set; }
    public int TotalHovers { get; private set; }
    public int TotalClicks { get; private set; }
    public int TotalPageTime { get; private set; }
    public List<ProductObservationRow> Observations { get; private set; } = new();
    public List<ProductPredictionRow> ProductPredictions { get; private set; } = new();
    public List<UserInteraction> WebsiteInteractions { get; private set; } = new();
    public DateTime ObservationPeriodStartUtc { get; private set; }
    public DateTime ObservationPeriodEndUtc { get; private set; }


    public async Task<IActionResult> OnPostTrainModelAsync(CancellationToken cancellationToken)
    {
        try
        {
            var historyStartUtc = await _context.UserInteractions
                .Where(x => x.ProductId.HasValue)
                .Select(x => (DateTime?)x.TimestampUtc)
                .MinAsync(cancellationToken);
            if (!historyStartUtc.HasValue)
            {
                throw new InvalidOperationException(
                    "There are no product interactions to train on."
                );
            }
            var utcHistoryStart = DateTime.SpecifyKind(
                historyStartUtc.Value,
                DateTimeKind.Utc
            );
            var historyEndUtc = DateTime.UtcNow;
            var trainingDataPath =
                await _exporter.ExportTrainingDataAsync(
                    utcHistoryStart,
                    historyEndUtc,
                    cancellationToken: cancellationToken
                );
            var trainingJson = await System.IO.File.ReadAllTextAsync(
                trainingDataPath,
                cancellationToken
            );
            using var document = JsonDocument.Parse(trainingJson);
            if (document.RootElement.GetArrayLength() < 10)
            {
                throw new InvalidOperationException(
                    "There are not enough real training examples yet. " +
                    "Continue collecting interactions before training."
                );
            }
            var trainingDirectory = Path.Combine(
                _environment.ContentRootPath,
                "SupervisedLearner",
                "node-training"
            );
            var scriptPath = Path.Combine(
                trainingDirectory,
                "train.js"
            );
            var startInfo = new ProcessStartInfo
            {
                FileName = "node",
                WorkingDirectory = trainingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(scriptPath);
            using var process = new Process { StartInfo = startInfo };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(cancellationToken);
            var output = await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Training failed: {error}\n{output}"
                );
            }
            TempData["PredictionImportMessage"] = "Model successfully retrained using real interaction data.";
        }
        catch (Exception ex) when (
            ex is InvalidOperationException ||
            ex is FileNotFoundException ||
            ex is System.ComponentModel.Win32Exception ||
            ex is JsonException)
        {
            TempData["PredictionImportMessage"] = $"Unable to train model: {ex.Message}";
        }
        return RedirectToPage();
    }


    public async Task<IActionResult> OnPostRefreshEngagementsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _exporter.ExportProductObservationsAsync(cancellationToken);
            var trainingDirectory = Path.Combine(
                _environment.ContentRootPath,
                "SupervisedLearner",
                "node-training"
            );
            var scriptPath = Path.Combine(
                trainingDirectory,
                //changed because predictions were cut
                "observe.js"
            );
            var startInfo = new ProcessStartInfo
            {
                FileName = "node",
                WorkingDirectory = trainingDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(scriptPath);
            using var process = new Process { StartInfo = startInfo };
            process.Start();
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(cancellationToken);
            await outputTask;
            var error = await errorTask;
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Prediction script failed: {error}");
            }
            var importedCount = await _exporter.ImportPredictionsAsync(cancellationToken);
            TempData["PredictionImportMessage"] = $"Engagement analysis completed. {importedCount} new results imported.";
        }
        catch (Exception ex) when (
            ex is InvalidOperationException ||
            ex is FileNotFoundException ||
            ex is System.ComponentModel.Win32Exception)
        {
            TempData["PredictionImportMessage"] = $"Unable to refresh engagement results: {ex.Message}";
        }
        return RedirectToPage();
    }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        //Calculate summary values from all recorded interactions
        TotalInteractions = await _context.UserInteractions
            .CountAsync(cancellationToken);
        TotalHovers = await _context.UserInteractions
            .CountAsync(
                x => EF.Functions.Like(x.InteractionType, "%hover%"),
                cancellationToken);
        TotalClicks = await _context.UserInteractions
            .CountAsync(
                x => EF.Functions.Like(x.InteractionType, "%click%"),
                cancellationToken);
        TotalPageTime = await _context.UserInteractions
            .Where(x => x.InteractionType == "page_duration")
            .Select(x => (int?)x.DurationMilliseconds)
            .SumAsync(cancellationToken) ?? 0;
        WebsiteInteractions = await _context.UserInteractions
            .AsNoTracking()
            .OrderByDescending(x => x.TimestampUtc)
            .ToListAsync(cancellationToken);
        //Seven-day observation window
        ObservationPeriodEndUtc = DateTime.UtcNow;
        ObservationPeriodStartUtc = ObservationPeriodEndUtc.AddDays(-7);
        //Gets current products
        var products = await _context.Products
            .AsNoTracking()
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
        //Gets recent product interactions
        var recentInteractions = await _context.UserInteractions
            .AsNoTracking()
            .Where(x =>
                x.ProductId.HasValue &&
                x.TimestampUtc >= ObservationPeriodStartUtc &&
                x.TimestampUtc <= ObservationPeriodEndUtc)
            .ToListAsync(cancellationToken);
        //Group interactions by product Id
        var interactionsByProduct = recentInteractions
            .ToLookup(x => x.ProductId);
        //Build activity data for each current product
        Observations = products.Select(product =>
        {
            var productObservationStart =
                product.DateAdded > ObservationPeriodStartUtc
                    ? product.DateAdded
                    : ObservationPeriodStartUtc;

            var productRecords = interactionsByProduct[product.ID]
                .Where(x => x.TimestampUtc >= productObservationStart)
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
                TotalHovers = hoverRecords.Count,
                TitleHovers = productRecords.Count(
                    x => x.InteractionType == "title_hover"),
                ImageHovers = productRecords.Count(
                    x => x.InteractionType == "image_hover"),
                TotalClicks = productRecords.Count(
                    x => x.InteractionType == "click"),
                ProductClicks = productRecords.Count(
                    x => x.InteractionType == "product_click"),
                ImageClicks = productRecords.Count(
                    x => x.InteractionType == "image_click"),
                AverageHoverDuration = hoverRecords.Count == 0
                    ? 0
                    : hoverRecords.Average(x => x.DurationMilliseconds),
                UniquePages = productRecords
                    .Select(x => x.Page)
                    .Distinct()
                    .Count(),
                LastInteractionUtc = productRecords
                    .Select(x => (DateTime?)x.TimestampUtc)
                    .Max()
            };
        }).ToList();

        //Retrieve saved engagement results, newest first
        var predictions = await _context.ProductEngagementPredictions
            .AsNoTracking()
            .OrderByDescending(x => x.PredictionDateUtc)
            .ThenByDescending(x => x.ID)
            .ToListAsync(cancellationToken);

        //Keep the newest result for each product
        var latestPredictions = predictions
            .GroupBy(x => x.ProductId)
            .ToDictionary(group => group.Key, group => group.First());

        //Include every current product, even without an engagement result
        ProductPredictions = products.Select(product =>
        {
            latestPredictions.TryGetValue(product.ID, out var prediction);
            return new ProductPredictionRow
            {
                ProductId = product.ID,
                ProductName = product.Name,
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