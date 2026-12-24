using System.Text.Json.Serialization;
using Aurenor.Cards.Api;
using Aurenor.Cards.Api.Adapters;
using Aurenor.Cards.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<CardExceptionHandler>();
builder.Services.AddHealthChecks();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICardStore, InMemoryCardStore>();
builder.Services.AddSingleton<IPanVault, InMemoryPanVault>();
builder.Services.AddSingleton<IAuthorisationStore, InMemoryAuthorisationStore>();
builder.Services.AddSingleton<IDisputeStore, InMemoryDisputeStore>();
builder.Services.AddSingleton<IAccountBalances, StubAccountBalances>();
builder.Services.AddSingleton<CardIssuingService>();
builder.Services.AddSingleton<AuthorisationService>();
builder.Services.AddSingleton<DisputeService>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();
app.MapHealthChecks("/health");
app.MapCardsApi();

app.Run();

/// <summary>Entry point, visible to the API tests.</summary>
public partial class Program
{
}
