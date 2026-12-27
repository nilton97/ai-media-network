using System.Text.Json;
using System.Text.RegularExpressions;
using AIMediaNetwork.Application;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AIMediaNetwork.Infrastructure.Data;

public partial class AppDb(DbContextOptions<AppDb> options) : DbContext(options), IAppDb
{
    public DbSet<Network> Networks => Set<Network>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Niche> Niches => Set<Niche>();
    public DbSet<Channel> Channels => Set<Channel>();
    public DbSet<TvProgram> Programs => Set<TvProgram>();
    public DbSet<ChannelProgram> ChannelPrograms => Set<ChannelProgram>();
    public DbSet<ProgramCharacter> ProgramCharacters => Set<ProgramCharacter>();
    public DbSet<ProgramSlot> Slots => Set<ProgramSlot>();
    public DbSet<PlatformAccount> PlatformAccounts => Set<PlatformAccount>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Episode> Episodes => Set<Episode>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<ScriptVersion> Scripts => Set<ScriptVersion>();
    public DbSet<MediaAsset> Assets => Set<MediaAsset>();
    public DbSet<QualityCheck> QualityChecks => Set<QualityCheck>();
    public DbSet<PublishingJob> PublishingJobs => Set<PublishingJob>();
    public DbSet<VideoMetric> Metrics => Set<VideoMetric>();
    public DbSet<VirtualCharacter> Characters => Set<VirtualCharacter>();
    public DbSet<AiModel> AiModels => Set<AiModel>();
    public DbSet<AgentDefinition> Agents => Set<AgentDefinition>();
    public DbSet<PromptVersion> Prompts => Set<PromptVersion>();
    public DbSet<AgentExecution> AgentExecutions => Set<AgentExecution>();
    public DbSet<CostEntry> Costs => Set<CostEntry>();
    public DbSet<WorkflowExecution> Workflows => Set<WorkflowExecution>();
    public DbSet<StepExecution> Steps => Set<StepExecution>();
    public DbSet<ApprovalTask> Approvals => Set<ApprovalTask>();
    public DbSet<WorkerDefinition> Workers => Set<WorkerDefinition>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    public async Task InTransactionAsync(Func<Task> work, CancellationToken ct = default)
    {
        if (Database.CurrentTransaction is not null) { await work(); return; }
        await using var transaction = await Database.BeginTransactionAsync(ct);
        await work();
        await transaction.CommitAsync(ct);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
        builder.Properties<decimal>().HavePrecision(14, 6);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Brand>().HasIndex(x => new { x.NetworkId, x.Name }).IsUnique();
        b.Entity<Niche>().HasIndex(x => new { x.NetworkId, x.Name }).IsUnique();
        b.Entity<Channel>().HasIndex(x => new { x.NetworkId, x.Name }).IsUnique();
        b.Entity<TvProgram>().ToTable("programs").HasIndex(x => new { x.NetworkId, x.Name }).IsUnique();
        b.Entity<ChannelProgram>().HasKey(x => new { x.ChannelId, x.ProgramId });
        b.Entity<ProgramCharacter>().HasKey(x => new { x.ProgramId, x.CharacterId });
        b.Entity<TvProgram>().HasMany(x => x.Characters).WithOne().HasForeignKey(x => x.ProgramId);
        b.Entity<ProgramCharacter>().HasOne(x => x.Character).WithMany().HasForeignKey(x => x.CharacterId);
        b.Entity<ProgramSlot>().ToTable("slots");
        b.Entity<ProgramSlot>().HasOne<ChannelProgram>().WithMany().HasForeignKey(x => new { x.ChannelId, x.ProgramId });
        b.Entity<PlatformAccount>().HasIndex(x => new { x.ChannelId, x.Platform }).IsUnique();
        b.Entity<AppUser>().ToTable("users").HasIndex(x => x.Email).IsUnique();
        b.Entity<AuditLog>().HasIndex(x => x.CreatedAt);
        b.Entity<Topic>().HasIndex(x => new { x.NicheId, x.Fingerprint }).IsUnique();
        b.Entity<Topic>().HasIndex(x => new { x.NicheId, x.Status, x.Score });
        JsonColumn(b.Entity<Topic>().Property(x => x.Sources));
        b.Entity<Episode>().HasIndex(x => new { x.ChannelId, x.PublishAt }).IsUnique().HasFilter("publish_at is not null and status <> 'Cancelled'");
        b.Entity<Episode>().HasIndex(x => x.Status);
        b.Entity<Episode>().Property(x => x.Version).IsRowVersion();
        b.Entity<Episode>().HasOne<ChannelProgram>().WithMany().HasForeignKey(x => new { x.ChannelId, x.ProgramId }).OnDelete(DeleteBehavior.Restrict);
        JsonColumn(b.Entity<Claim>().Property(x => x.Evidence));
        b.Entity<ScriptVersion>().ToTable("scripts");
        b.Entity<ScriptVersion>().HasIndex(x => new { x.EpisodeId, x.Number }).IsUnique();
        b.Entity<ScriptVersion>().HasIndex(x => x.EpisodeId).IsUnique().HasFilter("is_approved").HasDatabaseName("ux_scripts_one_approved");
        JsonColumn(b.Entity<ScriptVersion>().Property(x => x.Lines));
        JsonColumn(b.Entity<ScriptVersion>().Property(x => x.Translations));
        b.Entity<ScriptVersion>().Ignore(x => x.PlainText).Ignore(x => x.WordCount);
        b.Entity<MediaAsset>().ToTable("assets");
        JsonColumn(b.Entity<MediaAsset>().Property(x => x.Probe));
        b.Entity<PublishingJob>().HasIndex(x => new { x.EpisodeId, x.Format }).IsUnique();
        b.Entity<VideoMetric>().ToTable("metrics").HasIndex(x => new { x.PublishingJobId, x.Day }).IsUnique();
        b.Entity<VirtualCharacter>().ToTable("characters").HasIndex(x => new { x.NetworkId, x.Name }).IsUnique();
        b.Entity<AiModel>().HasIndex(x => new { x.Provider, x.Name }).IsUnique();
        b.Entity<AgentDefinition>().ToTable("agents").HasIndex(x => x.Key).IsUnique();
        b.Entity<AgentDefinition>().HasMany(x => x.Prompts).WithOne().HasForeignKey(x => x.AgentId);
        b.Entity<PromptVersion>().ToTable("prompts").HasIndex(x => new { x.AgentId, x.Number }).IsUnique();
        b.Entity<PromptVersion>().HasIndex(x => x.AgentId).IsUnique().HasFilter("is_active").HasDatabaseName("ux_prompts_one_active");
        b.Entity<AgentExecution>().HasIndex(x => x.EpisodeId);
        b.Entity<CostEntry>().ToTable("costs");
        b.Entity<CostEntry>().HasIndex(x => new { x.ChannelId, x.CreatedAt });
        b.Entity<CostEntry>().HasIndex(x => x.EpisodeId);
        b.Entity<WorkflowExecution>().ToTable("workflows").HasIndex(x => x.EpisodeId).IsUnique();
        b.Entity<StepExecution>().ToTable("steps").HasIndex(x => new { x.WorkflowId, x.Type, x.Revision }).IsUnique();
        b.Entity<StepExecution>().HasIndex(x => new { x.Status, x.LeaseUntil });
        b.Entity<ApprovalTask>().ToTable("approvals");
        b.Entity<ApprovalTask>().HasIndex(x => x.StepId).IsUnique();
        b.Entity<ApprovalTask>().HasIndex(x => x.Status);
        b.Entity<WorkerDefinition>().ToTable("workers").HasIndex(x => x.Key).IsUnique();
        b.Entity<OutboxMessage>().ToTable("outbox").HasIndex(x => x.CreatedAt).HasFilter("sent_at is null");
        b.Entity<ProgramSlot>().Ignore(x => x.EndMinute).Ignore(x => x.DayIndex).Ignore(x => x.LocalTime);

        // As chaves são criadas no código (UUID v7), não na base de dados.
        foreach (var entity in b.Model.GetEntityTypes())
        {
            if (entity.FindProperty("Id") is { } id) id.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
            entity.SetTableName(Snake(entity.GetTableName()!));
            foreach (var p in entity.GetProperties()) if (p.Name != nameof(Episode.Version)) p.SetColumnName(Snake(p.Name));
            foreach (var k in entity.GetKeys()) k.SetName(Snake(k.GetName()!));
            foreach (var f in entity.GetForeignKeys()) f.SetConstraintName(Snake(f.GetConstraintName()!));
            foreach (var i in entity.GetIndexes()) i.SetDatabaseName(Snake(i.GetDatabaseName()!));
        }
    }

    private static void JsonColumn<T>(PropertyBuilder<T> property)
    {
        property.HasColumnType("jsonb").HasConversion(v => JsonSerializer.Serialize(v, Json.Options), v => JsonSerializer.Deserialize<T>(v, Json.Options)!);
        property.Metadata.SetValueComparer(new ValueComparer<T>(
            (a, c) => JsonSerializer.Serialize(a, Json.Options) == JsonSerializer.Serialize(c, Json.Options),
            v => JsonSerializer.Serialize(v, Json.Options).GetHashCode(),
            v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, Json.Options), Json.Options)!));
    }

    private static string Snake(string name) => Word().Replace(name, "$1_$2").ToLowerInvariant();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex Word();
}
