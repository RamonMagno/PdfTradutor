using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using PdfTranslator.Api.Endpoints;
using PdfTranslator.Api.Workers;
using PdfTranslator.Application.Ai;
using PdfTranslator.Application.Translations;
using PdfTranslator.Infrastructure;

const long MaxUpload = 200 * 1024 * 1024;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<TranslationService>();
builder.Services.AddScoped<TranslationProcessor>();
builder.Services.AddScoped<AiSettingsService>();
builder.Services.AddHostedService<TranslationWorker>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = MaxUpload);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = MaxUpload);

var app = builder.Build();
await app.Services.MigrateDatabaseAsync();
using (var scope = app.Services.CreateScope())
    // shortcut: importa a configuração antiga (LmStudio__Url) uma vez; remover junto com a variável do docker-compose quando ninguém mais depender dela.
    await scope.ServiceProvider.GetRequiredService<AiSettingsService>().ImportLegacyLmStudioAsync(app.Configuration["LmStudio:Url"], "hy-mt3-7b");

app.UseExceptionHandler(HttpErrors.Handle);
app.MapTranslations();
app.MapAi();
app.UseDefaultFiles();
app.UseStaticFiles(); // front-end React compilado em wwwroot (ver Dockerfile)
app.Run();
