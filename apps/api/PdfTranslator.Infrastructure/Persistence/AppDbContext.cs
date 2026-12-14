using Microsoft.EntityFrameworkCore;
using PdfTranslator.Domain.Ai;
using PdfTranslator.Domain.Translations;

namespace PdfTranslator.Infrastructure.Persistence;

// Esquema versionado por migrations (pasta Migrations). Mudou o modelo? Gere uma migration (ver CLAUDE.md).
// Cada contexto tem o seu schema no Postgres: traducao (Traducoes, Trechos) e ia (conexões e modelos).
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    const string TranslationSchema = "traducao";
    const string AiSchema = "ia";

    public DbSet<Translation> Translations => Set<Translation>();
    public DbSet<Segment> Segments => Set<Segment>();
    public DbSet<AiConnection> AiConnections => Set<AiConnection>();
    public DbSet<AiModel> AiModels => Set<AiModel>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("unaccent"); // busca sem acento na listagem (TranslationRepository.Filtered)

        // Tabelas de tradução mantêm os nomes em português da versão original: não renomear sem migrar os dados.
        modelBuilder.Entity<Translation>(entity =>
        {
            entity.ToTable("Traducoes", TranslationSchema);
            entity.Property(translation => translation.OwnerId).HasColumnName("Dono");
            entity.HasIndex(translation => translation.OwnerId);
            entity.Property(translation => translation.FileName).HasColumnName("Arquivo");
            entity.Property(translation => translation.TargetLanguage).HasColumnName("IdiomaDestino");
            entity.Property(translation => translation.SourceLanguage).HasColumnName("IdiomaOrigem");
            entity.Property(translation => translation.Status).HasConversion(
                status => StatusNames.Of(status),
                name => StatusNames.Parse(name));
            entity.Property(translation => translation.TotalPages).HasColumnName("TotalPaginas");
            entity.Property(translation => translation.TranslatedPages).HasColumnName("PaginasTraduzidas");
            entity.Property(translation => translation.Error).HasColumnName("Erro");
            entity.Property(translation => translation.CreatedAt).HasColumnName("CriadoEm");
            entity.Property(translation => translation.UpdatedAt).HasColumnName("AtualizadoEm");
            entity.Property(translation => translation.PrioritizedAt).HasColumnName("PriorizadoEm");

            // Concorrência otimista pela coluna de sistema xmin do Postgres: API (pausar) e worker (progresso) gravam a mesma linha.
            entity.Property<uint>("xmin").IsRowVersion();
        });

        modelBuilder.Entity<Segment>(entity =>
        {
            entity.ToTable("Trechos", TranslationSchema);
            entity.Property(segment => segment.TranslationId).HasColumnName("TraducaoId");
            entity.Property(segment => segment.Page).HasColumnName("Pagina");
            entity.Property(segment => segment.Index).HasColumnName("Indice");
            entity.Property(segment => segment.Text).HasColumnName("Texto");
            entity.Property(segment => segment.SourceHash).HasColumnName("HashOriginal");
            entity.HasKey(segment => new { segment.TranslationId, segment.Page, segment.Index }).HasName("PK_Trechos");
            entity.HasOne<Translation>()
                .WithMany()
                .HasForeignKey(segment => segment.TranslationId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_Trechos_Traducoes_TraducaoId");
        });

        modelBuilder.Entity<AiConnection>(entity =>
        {
            entity.ToTable("AiConnections", AiSchema);
            entity.Property(connection => connection.Provider).HasConversion<string>();
            entity.Ignore(connection => connection.EffectiveBaseUrl);
            entity.HasIndex(connection => connection.OwnerId);
        });

        modelBuilder.Entity<AiModel>(entity =>
        {
            entity.ToTable("AiModels", AiSchema);
            entity.HasIndex(model => model.OwnerId);
            entity.HasOne<AiConnection>()
                .WithMany()
                .HasForeignKey(model => model.ConnectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
