using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
//Added for supervised learner
using BugBeading.TrainingData;
using BugBeading.Models;
using BugBeading.Data;
using Microsoft.AspNetCore.Identity;


var builder = WebApplication.CreateBuilder(args);

//Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddDbContext<InventoryContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("InventoryContextSQLite") ?? throw new InvalidOperationException("Connection string 'InventoryContext' not found.")));

//Add Learner Data
builder.Services.AddScoped<TrainingDataBuilder>();
builder.Services.AddScoped<TrainingDataExporter>();

//Added Identity config
builder.Services
    .AddDefaultIdentity<IdentityUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredLength = 12;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<InventoryContext>();

builder.Services.AddDatabaseDeveloperPageExceptionFilter();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
else
{
    app.UseDeveloperExceptionPage();
    app.UseMigrationsEndPoint();
}

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var context = services.GetRequiredService<InventoryContext>();
    //maybe help with migration issues?? update- it did
    context.Database.Migrate();
    DbInitializer.Initialize(context);
    await IdentitySeeder.InitializeAsync(services, app.Configuration);
}

app.UseHttpsRedirection();

app.UseRouting();
//added authentication here
app.UseAuthentication();

app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

//Temp development-only training data export
if (app.Environment.IsDevelopment())
{
    app.MapPost("/dev/export-training-data",
        async (
            TrainingDataExporter exporter,
            CancellationToken cancellationToken) =>
        {
            var historyEndUtc = DateTime.UtcNow;
            var historyStartUtc = historyEndUtc.AddDays(-30);
            var outputPath = await exporter.ExportTrainingDataAsync(
                historyStartUtc,
                historyEndUtc,
                periodDays: 7,
                cancellationToken);
            return Results.Ok(new{message = "Training data exported successfully.",filePath = outputPath});
        });
    //Export current product observations for TensorFlow.js
    app.MapPost("/dev/export-product-observations",
        async (
            TrainingDataExporter exporter,
            CancellationToken cancellationToken) =>
        {
            var outputPath =
                await exporter.ExportProductObservationsAsync(cancellationToken);
            return Results.Ok(new{message = "Product observations exported successfully.", filePath = outputPath});
        });
    app.MapPost("/dev/import-predictions",
    async (
        TrainingDataExporter exporter,
        CancellationToken cancellationToken) =>
    {
        try
        {
            var importedCount = await exporter.ImportPredictionsAsync(cancellationToken);
            return Results.Ok(new
            {message = "Predictions imported successfully.", importedCount});
        }
        catch (FileNotFoundException ex)
        {
            return Results.NotFound(new{message = ex.Message});
        }
        catch (InvalidOperationException ex)
        {
            return Results.BadRequest(new{message = ex.Message});
        }
    });
}

//Saves visitor interaction records, for InteractionTracker.js
app.MapPost("/api/interactions",
    async (UserInteractionRequest request, InventoryContext context, HttpContext httpContext) =>
    {
        //Ignore admins PLEASE
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        //Validate incoming data
        if (string.IsNullOrWhiteSpace(request.InteractionType) ||
            string.IsNullOrWhiteSpace(request.ElementType) ||
            string.IsNullOrWhiteSpace(request.Page) ||
            request.Timestamp == default ||
            request.DurationMilliseconds < 0 ||
            request.DurationMilliseconds > 40000 ||
            (request.ProductId.HasValue && request.ProductId <= 0))
        {
            return Results.BadRequest("Bad interaction data");
        }
        if (request.InteractionType.Length > 50 ||
            request.ElementType.Length > 100 ||
            request.Page.Length > 200)
        {
            return Results.BadRequest("Interaction data exceeds permitted length");
        }
        //Incoming request -> database
        var interaction = new UserInteraction
        {
            InteractionType = request.InteractionType,
            ElementType = request.ElementType,
            ProductId = request.ProductId,
            DurationMilliseconds = request.DurationMilliseconds,
            Page = request.Page,
            TimestampUtc = request.Timestamp.UtcDateTime
        };
        //Saave to SQLite
        context.UserInteractions.Add(interaction);
        await context.SaveChangesAsync();
        return Results.Ok(new
        {
            message = "Interaction saved successfully.",
            id = interaction.Id
        });
    })
    //only visitors get their data saved (maybe not needed?)
    .AllowAnonymous();

app.Run();