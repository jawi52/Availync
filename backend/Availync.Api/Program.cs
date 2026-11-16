using Availync.Api.Dev;
using Availync.Api.Marketplace;
using Microsoft.EntityFrameworkCore;
var builder = WebApplication.CreateBuilder(args);

var builder = WebApplication.CreateBuilder(args);

// Register MVC controllers and OpenAPI.
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSingleton(new Availync.Data.SqlConnectionFactory(
    builder.Configuration.GetConnectionString("DefaultConnection")!));
builder.Services.AddDbContext<Availync.Identity.AvailyncIdentityDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));
builder.Services.AddMarketplaceServices();

var app = builder.Build();

if (await app.UseDemoSeederAsync(args)) return;

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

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
