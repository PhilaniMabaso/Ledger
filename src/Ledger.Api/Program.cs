using Ledger.Api.Data;
using Ledger.Api.Serialization;
using Ledger.Core;
using Ledger.Core.Abstractions;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new MoneyJsonConverter()));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

var connectionString = builder.Configuration.GetConnectionString("Ledger")
    ?? throw new InvalidOperationException("Connection string 'ConnectionStrings:Ledger' is not configured.");

builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IAdjustmentRepository>(_ => new SqlAdjustmentRepository(connectionString));
builder.Services.AddScoped<LedgerService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapControllers();

app.Run();

public partial class Program;
