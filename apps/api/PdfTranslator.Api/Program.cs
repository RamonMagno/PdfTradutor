using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using PdfTranslator.Api;
using PdfTranslator.Api.Endpoints;
using PdfTranslator.Api.Workers;
using PdfTranslator.Application.Ai;
using PdfTranslator.Application.Translations;
using PdfTranslator.Infrastructure;

const long MaxUploadBytes = 200 * 1024 * 1024;
const string LegacyLmStudioModelId = "hy-mt3-7b";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddPdfTranslatorAuth(builder.Configuration);
builder.Services.AddIdentityProviderProxy(builder.Configuration);
builder.Services.AddScoped<TranslationService>();
builder.Services.AddScoped<TranslationProcessor>();
builder.Services.AddScoped<AiSettingsService>();
builder.Services.AddHostedService<TranslationWorker>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = MaxUploadBytes);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = MaxUploadBytes);

var app = builder.Build();

await app.Services.MigrateDatabaseAsync();

using (var scope = app.Services.CreateScope())
{
    // shortcut: importa a configuração antiga (LmStudio__Url) uma vez; remover junto com a variável do docker-compose quando ninguém mais depender dela.
    var aiSettings = scope.ServiceProvider.GetRequiredService<AiSettingsService>();
    await aiSettings.ImportLegacyLmStudioAsync(app.Configuration["LmStudio:Url"], LegacyLmStudioModelId);
}

app.UseExceptionHandler(HttpErrors.Handle);
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseCsrfHeaderCheck(app.Configuration);

// dados de cada usuário: exigem login (cookie do front ou Bearer de app externo); os estáticos continuam públicos
var userData = app.MapGroup("")
    .RequireAuthorization()
    .RequireCors(AuthSetup.ExternalAppsCorsPolicy);
userData.MapTranslations();
userData.MapAi();
app.MapAuth();
app.MapReverseProxy(); // tela de login do Keycloak (rede interna) em /idp/...: ver IdentityProviderProxy
app.UseDefaultFiles();
app.UseStaticFiles(); // front-end React compilado em wwwroot (ver Dockerfile)
app.Run();
