
using Availync.Api.Extensions;
using Availync.Data;
using Availync.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Register MVC controllers and OpenAPI.
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Register the SQL connection factory exactly once.
var connectionString =
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is missing.");

builder.Services.AddSingleton(
    new SqlConnectionFactory(connectionString));

// Identity database context.
builder.Services.AddDbContext<AvailyncIdentityDbContext>(
    options => options.UseSqlServer(connectionString));

// Register authentication, authorization and supporting services.
builder.Services.AddAvailyncAuth(
    builder.Configuration,
    builder.Environment);

var app = builder.Build();

// Handle unexpected errors and HTTP error responses.
app.UseExceptionHandler();
app.UseStatusCodePages();

// Redirect HTTP requests to HTTPS.
app.UseHttpsRedirection();

// Configure the request pipeline.
app.UseRouting();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// OpenAPI is available in development.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Map API controllers once.
app.MapControllers();

app.Run();

// Required for integration testing with WebApplicationFactory.
public partial class Program { }
