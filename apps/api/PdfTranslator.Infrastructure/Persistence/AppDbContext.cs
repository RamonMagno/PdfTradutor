using Microsoft.EntityFrameworkCore;
using PdfTranslator.Domain.Ai;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Infrastructure.Persistence;

// Esquema versionado por migrations (pasta Migrations). Mudou o modelo? Gere uma migration (ver CLAUDE.md).
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Translation> Translations => Set<Translation>();
    public DbSet<Segment> Segments => Set<Segment>();
    public DbSet<AiConnection> AiConnections => Set<AiConnection>();
    public DbSet<AiModel> AiModels => Set<AiModel>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("unaccent"); // busca sem acento na listagem (TranslationRepository.Filtered)
        // Tabelas de tradução mantêm os nomes em português da versão original: não renomear sem migrar os dados.
        b.Entity<Translation>(e =>
        {
            e.ToTable("Traducoes");
            e.Property(t => t.FileName).HasColumnName("Arquivo");
            e.Property(t => t.TargetLanguage).HasColumnName("IdiomaDestino");
            e.Property(t => t.SourceLanguage).HasColumnName("IdiomaOrigem");
            e.Property(t => t.Status).HasConversion(s => StatusNames.Of(s), s => StatusNames.Parse(s));
            e.Property(t => t.TotalPages).HasColumnName("TotalPaginas");
            e.Property(t => t.TranslatedPages).HasColumnName("PaginasTraduzidas");
            e.Property(t => t.Error).HasColumnName("Erro");
            e.Property(t => t.CreatedAt).HasColumnName("CriadoEm");
            e.Property(t => t.UpdatedAt).HasColumnName("AtualizadoEm");
            // Concorrência otimista pela coluna de sistema xmin do Postgres: API (pausar) e worker (progresso) gravam a mesma linha.
            e.Property<uint>("xmin").IsRowVersion();
        });
        b.Entity<Segment>(e =>
        {
            e.ToTable("Trechos");
            e.Property(s => s.TranslationId).HasColumnName("TraducaoId");
            e.Property(s => s.Page).HasColumnName("Pagina");
            e.Property(s => s.Index).HasColumnName("Indice");
            e.Property(s => s.Text).HasColumnName("Texto");
            e.Property(s => s.SourceHash).HasColumnName("HashOriginal");
            e.HasKey(s => new { s.TranslationId, s.Page, s.Index }).HasName("PK_Trechos");
            e.HasOne<Translation>().WithMany().HasForeignKey(s => s.TranslationId).OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_Trechos_Traducoes_TraducaoId");
        });

        b.Entity<AiConnection>(e =>
        {
            e.Property(c => c.Provider).HasConversion<string>();
            e.Ignore(c => c.EffectiveBaseUrl);
        });
        b.Entity<AiModel>(e =>
            e.HasOne<AiConnection>().WithMany().HasForeignKey(m => m.ConnectionId).OnDelete(DeleteBehavior.Cascade));
    }
}
