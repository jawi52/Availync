using Availync.Api.Dev;
using Availync.Api.Marketplace;
using Microsoft.EntityFrameworkCore;
var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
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

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.Run();

