using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PdfTranslator.Application.Abstractions;
using PdfTranslator.Infrastructure.Ai;
using PdfTranslator.Infrastructure.Pdf;
using PdfTranslator.Infrastructure.Persistence;
using PdfTranslator.Infrastructure.Storage;
using QuestPDF.Infrastructure;

namespace PdfTranslator.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Liga as interfaces da Application às implementações. Configuração: ConnectionStrings:Db, Dados.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration cfg)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false; // emoji/símbolos fora da fonte viram caixa em vez de derrubar a tradução
        QuestPDF.Settings.UseSystemFonts = true; // serifa/mono do PdfWriter: Liberation no Docker (fonts-liberation), Times/Consolas no Windows

        var data = cfg["Dados"] ?? "/dados";
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cfg.GetConnectionString("Db")));
        services.AddScoped<ITranslationRepository, TranslationRepository>();
        services.AddScoped<IAiSettingsRepository, AiSettingsRepository>();
        services.AddSingleton<ITranslationFiles>(new DiskTranslationFiles(data));
        services.AddSingleton<IPdfReader, PdfReader>();
        services.AddSingleton<IPdfWriter, PdfWriter>();

        // As chaves mestras ficam no volume de dados: sem elas, as chaves de API gravadas no banco não podem ser lidas.
        services.AddDataProtection().SetApplicationName("PdfTranslator").PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(data, ".chaves")));
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddHttpClient(AiClientFactory.HttpClientName, c => c.Timeout = TimeSpan.FromMinutes(5));
        services.AddSingleton<IAiClientFactory, AiClientFactory>();
        return services;
    }

    /// <summary>Cria ou atualiza o esquema do banco aplicando as migrations pendentes.</summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
        // Bancos criados antes das migrations (por EnsureCreated) já têm o esquema da InitialSchema: marca como aplicada.
        // Se o banco ainda não existe, o MigrateAsync cria do zero.
        if (await db.CanConnectAsync()) await db.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
            INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
            SELECT {0}, '10.0.15' WHERE to_regclass('public."Traducoes"') IS NOT NULL
            ON CONFLICT DO NOTHING;
            """, InitialSchemaId);
        await db.MigrateAsync();
    }

    const string InitialSchemaId = "20261206013956_InitialSchema";
}
