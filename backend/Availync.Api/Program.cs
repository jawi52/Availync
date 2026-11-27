using Availync.Api.Dev;
using Availync.Api.Extensions;
using Availync.Api.Marketplace;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Register MVC controllers and OpenAPI.
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Register the concrete SQL connection factory.
builder.Services.AddSingleton(
    new Availync.Data.SqlConnectionFactory(
        builder.Configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException(
            "ConnectionStrings:DefaultConnection is not configured.")));

// Identity database.
builder.Services.AddDbContext<
    Availync.Identity.AvailyncIdentityDbContext>(
    options =>
        options.UseSqlServer(
            builder.Configuration.GetConnectionString("DefaultConnection")));

// Register marketplace services.
builder.Services.AddMarketplaceServices();

// Register authentication and authorization.
builder.Services.AddAvailyncAuth(
    builder.Configuration,
    builder.Environment);

// Register catalogue repositories and the temporary
// provider-index refresher.
builder.Services.AddAvailyncCatalogue();

builder.Services.AddAvailyncAvailability();

var app = builder.Build();

if (await app.UseDemoSeederAsync(args))
{
    return;
}

// Configure the request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Required for integration testing with WebApplicationFactory.
public partial class Program { }