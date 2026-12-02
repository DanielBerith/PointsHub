using System.Text.Json.Serialization;
using PointsHub.Api.Endpoints;
using PointsHub.Api.Http;
using PointsHub.Application;
using PointsHub.Application.Abstractions;
using PointsHub.Infrastructure;
using PointsHub.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapOpenApi();

app.MapProgrammeEndpoints();
app.MapMemberEndpoints();
app.MapPurchaseEndpoints();
app.MapRedemptionEndpoints();
app.MapJobEndpoints();
app.MapAuditEndpoints();

await app.Services.InitialiseDatabaseAsync();
await app.RunAsync();
