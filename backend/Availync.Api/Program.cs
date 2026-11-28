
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

// Register password reset and email services.
builder.Services.AddAvailyncPasswordReset(
    builder.Configuration,
    builder.Environment);

// Register authentication and authorization.
builder.Services.AddAvailyncAuth(
    builder.Configuration,
    builder.Environment);

// Register the singleton search engine host and its provider refresher.
builder.Services.AddAvailyncEngineHost();

builder.Services.AddAvailyncAvailability();

// Register the singleton search engine host and its provider refresher.
builder.Services.AddAvailyncEngineHost();

// Register availability services.
builder.Services.AddAvailyncAvailability();

// Register team builder.
builder.Services.AddAvailyncTeamBuilder();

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

// Required for integration testing with WebApplicationFactory.
app.Run();

public partial class Program { }
