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
    const string InitialSchemaId = "20261206013956_InitialSchema";

    /// <summary>Liga as interfaces da Application às implementações. Configuração: ConnectionStrings:Db, Dados.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false; // emoji/símbolos fora da fonte viram caixa em vez de derrubar a tradução
        QuestPDF.Settings.UseSystemFonts = true; // serifa/mono do PdfWriter: Liberation no Docker (fonts-liberation), Times/Consolas no Windows

        var dataFolder = configuration["Dados"] ?? "/dados";

        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(configuration.GetConnectionString("Db")));
        services.AddScoped<ITranslationRepository, TranslationRepository>();
        services.AddScoped<IAiSettingsRepository, AiSettingsRepository>();
        services.AddSingleton<ITranslationFiles>(new DiskTranslationFiles(dataFolder));
        services.AddSingleton<IPdfReader, PdfReader>();
        services.AddSingleton<IPdfWriter, PdfWriter>();

        // As chaves mestras ficam no volume de dados: sem elas, as chaves de API gravadas no banco não podem ser lidas.
        var keysFolder = new DirectoryInfo(Path.Combine(dataFolder, ".chaves"));
        services.AddDataProtection()
            .SetApplicationName("PdfTranslator")
            .PersistKeysToFileSystem(keysFolder);
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();

        services.AddHttpClient(AiClientFactory.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5));
        services.AddSingleton<IAiClientFactory, AiClientFactory>();

        return services;
    }

    /// <summary>Cria ou atualiza o esquema do banco aplicando as migrations pendentes.</summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;

        // Bancos criados antes das migrations (por EnsureCreated) já têm o esquema da InitialSchema: marca como aplicada.
        // Se o banco ainda não existe, o MigrateAsync cria do zero.
        if (await database.CanConnectAsync())
        {
            await database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" ("MigrationId" varchar(150) PRIMARY KEY, "ProductVersion" varchar(32) NOT NULL);
                INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                SELECT {0}, '10.0.15' WHERE to_regclass('public."Traducoes"') IS NOT NULL
                ON CONFLICT DO NOTHING;
                """, InitialSchemaId);
        }

        await database.MigrateAsync();
    }
}
