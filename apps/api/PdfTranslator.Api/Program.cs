using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using PdfTranslator.Api.Endpoints;
using PdfTranslator.Api.Workers;
using PdfTranslator.Application.Ai;
using PdfTranslator.Application.Translations;
using PdfTranslator.Infrastructure;

const long MaxUploadBytes = 200 * 1024 * 1024;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<TranslationService>();
builder.Services.AddScoped<TranslationProcessor>();
builder.Services.AddScoped<AiSettingsService>();
builder.Services.AddHostedService<TranslationWorker>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = MaxUploadBytes);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = MaxUploadBytes);

var app = builder.Build();

await app.Services.MigrateDatabaseAsync();

app.UseExceptionHandler(HttpErrors.Handle);
app.MapTranslations();
app.MapAi();
app.UseDefaultFiles();
app.UseStaticFiles(); // front-end React compilado em wwwroot (ver Dockerfile)
app.Run();
