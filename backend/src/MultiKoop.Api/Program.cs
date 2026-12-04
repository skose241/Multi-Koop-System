using Microsoft.EntityFrameworkCore;
using MultiKoop.Api.Common.Cqrs;
using MultiKoop.Api.Common.Errors;
using MultiKoop.Api.Common.Persistence;
using MultiKoop.Api.Modules.System;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, services, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .ReadFrom.Services(services));

builder.Services.AddDbContext<AppDbContext>(o => o
    .UseNpgsql(builder.Configuration.GetConnectionString("Default"))
    .UseSnakeCaseNamingConvention());

builder.Services.AddCqrs(typeof(Program).Assembly);
builder.Services.AddApiErrors();
builder.Services.AddOpenApi();

builder.Services.AddCors(o => o.AddPolicy("Development", p => p
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

// Modüller (yeni modül = bir satır).
builder.Services.AddSystemModule();

if (builder.Environment.IsDevelopment())
    builder.Services.AddHostedService<DevelopmentMigrationRunner>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    app.UseCors("Development");
    app.MapOpenApi(); // /openapi/v1.json
}

app.MapSystemEndpoints();

app.Run();

// WebApplicationFactory<Program> için.
public partial class Program;
