namespace AIMediaNetwork.Domain;

public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Dados que pertencem a uma rede. É o limite de isolamento.</summary>
public interface INetworkScoped { Guid NetworkId { get; } }

public class Network : Entity
{
    public required string Name { get; set; }
    public string TimeZone { get; set; } = "Europe/Lisbon";
    public decimal MonthlyBudget { get; set; } = 100m;
}

public class Brand : Entity, INetworkScoped
{
    public Guid NetworkId { get; set; }
    public required string Name { get; set; }
    /// <summary>Tema visual usado pelo motor de vídeo (personagens, cores, estúdio).</summary>
    public string Theme { get; set; } = "futureverse";
}

/// <summary>Um nicho é configuração. Novos nichos criam-se no dashboard, sem alterar código.</summary>
public class Niche : Entity, INetworkScoped
{
    public Guid NetworkId { get; set; }
    public required string Name { get; set; }
    public string Description { get; set; } = "";
    public string Audience { get; set; } = "Público geral";
    public string Tone { get; set; } = "Claro, curioso e direto";
    public List<string> Keywords { get; set; } = [];
    public List<string> ForbiddenTopics { get; set; } = [];
    public List<string> FeedUrls { get; set; } = [];
    public string EditorialRule { get; set; } = "";
    /// <summary>Afirmações sobre pessoas exigem duas fontes independentes.</summary>
    public bool RequiresTwoSources { get; set; }
    public bool IsForKids { get; set; }
    /// <summary>Proíbe conselhos: finanças, saúde, direito e política.</summary>
    public bool IsSensitive { get; set; }
    public int LaunchWave { get; set; } = 1;
}

public class Channel : Entity, INetworkScoped
{
    public Guid NetworkId { get; set; }
    public Guid BrandId { get; set; }
    public Brand? Brand { get; set; }
    public Guid NicheId { get; set; }
    public Niche? Niche { get; set; }
    public required string Name { get; set; }
    public string Language { get; set; } = "pt";
    public List<string> TranslationLanguages { get; set; } = ["en", "es"];
    public bool IsActive { get; set; }
    public decimal MonthlyBudget { get; set; } = 20m;
    public List<ChannelProgram> Programs { get; set; } = [];
}

public class TvProgram : Entity, INetworkScoped
{
    public Guid NetworkId { get; set; }
    public required string Name { get; set; }
    public string Description { get; set; } = "";
    public DebateFormat Format { get; set; } = DebateFormat.Conversation;
    public int TargetSeconds { get; set; } = 180;
    public int Rounds { get; set; } = 3;
    public decimal EpisodeBudget { get; set; } = 3m;
    public List<ChannelProgram> Channels { get; set; } = [];
    public List<ProgramCharacter> Characters { get; set; } = [];
}

public class ChannelProgram
{
    public Guid ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public Guid ProgramId { get; set; }
    public TvProgram? Program { get; set; }
}

/// <summary>Um espaço semanal na grelha. Os minutos contam desde segunda-feira às 00:00, hora local.</summary>
public class ProgramSlot : Entity
{
    public const int MinutesPerWeek = 7 * 24 * 60;
    public Guid ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public Guid ProgramId { get; set; }
    public TvProgram? Program { get; set; }
    public int StartMinute { get; set; }
    public int DurationMinutes { get; set; } = 30;
    public bool IsActive { get; set; } = true;

    public int EndMinute => StartMinute + DurationMinutes;
    public int DayIndex => StartMinute / 1440;
    public TimeOnly LocalTime => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(StartMinute % 1440));

    public static ProgramSlot Create(Guid channelId, Guid programId, int dayIndex, TimeOnly time, int duration)
    {
        if (dayIndex is < 0 or > 6) throw new DomainException("O dia da semana é inválido.");
        if (duration is < 5 or > 240) throw new DomainException("A duração tem de estar entre 5 e 240 minutos.");
        var start = dayIndex * 1440 + time.Hour * 60 + time.Minute;
        if (start + duration > MinutesPerWeek) throw new DomainException("O espaço não pode passar da meia-noite de domingo.");
        return new ProgramSlot { ChannelId = channelId, ProgramId = programId, StartMinute = start, DurationMinutes = duration };
    }

    /// <summary>Próxima ocorrência em UTC. Trata a mudança de hora: horas inexistentes avançam uma hora.</summary>
    public DateTimeOffset NextOccurrence(DateTimeOffset after, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(after, zone).DateTime;
        var monday = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7));
        for (var week = 0; ; week++)
        {
            var candidate = DateTime.SpecifyKind(monday.AddDays(7 * week).AddMinutes(StartMinute), DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(candidate)) candidate = candidate.AddHours(1);
            var utc = new DateTimeOffset(candidate, zone.GetUtcOffset(candidate)).ToUniversalTime();
            if (utc > after) return utc;
        }
    }
}

public class PlatformAccount : Entity
{
    public Guid ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public string Platform { get; set; } = "YouTube";
    public string ExternalChannelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>Token de renovação cifrado. Nunca sai do servidor.</summary>
    public string ProtectedRefreshToken { get; set; } = "";
    public DateTimeOffset? LastUsedAt { get; set; }
}

public class AppUser : Entity
{
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public string Role { get; set; } = Roles.Reader;
    public bool IsActive { get; set; } = true;
    public int FailedLogins { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
}

public class AuditLog : Entity
{
    public string UserName { get; set; } = "sistema";
    public required string Action { get; set; }
    public string Target { get; set; } = "";
    public string Detail { get; set; } = "";
}

public class DomainException(string message) : Exception(message);
