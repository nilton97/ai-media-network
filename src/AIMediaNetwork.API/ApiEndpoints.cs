using AIMediaNetwork.Application;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.API;

public static class ApiEndpoints
{
    public record NewTopic(Guid NicheId, string Title, string Summary, List<string> SourceUrls);
    public record NewEpisode(Guid TopicId, Guid ChannelId, Guid ProgramId, DateTimeOffset? PublishAt);

    public static void MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization("Api").DisableAntiforgery();
        api.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (DomainException ex) { return Results.Problem(ex.Message, statusCode: 422, title: "Pedido recusado"); }
        });

        api.MapGet("/channels", async (IAppDb db, CancellationToken ct) => Results.Json(await db.Channels.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, Niche = c.Niche!.Name, c.NicheId, Brand = c.Brand!.Name, c.Language, c.IsActive, Programs = c.Programs.Select(p => new { p.ProgramId, p.Program!.Name }) }).ToListAsync(ct), Json.Options));

        api.MapGet("/topics", async (IAppDb db, Guid? nicheId, TopicStatus? status, int? take, CancellationToken ct) => Results.Json(await db.Topics.AsNoTracking()
            .Where(t => (nicheId == null || t.NicheId == nicheId) && (status == null || t.Status == status)).OrderByDescending(t => t.CreatedAt).Take(Math.Clamp(take ?? 50, 1, 200))
            .Select(t => new { t.Id, t.NicheId, t.Title, t.Summary, t.Sources, t.Relevance, t.Freshness, t.Confidence, t.Score, t.Status, t.CreatedAt }).ToListAsync(ct), Json.Options));

        api.MapPost("/topics", async (NewTopic body, TopicService topics, CancellationToken ct) =>
        {
            var topic = await topics.CreateAsync(body.NicheId, body.Title, body.Summary, body.SourceUrls, ct);
            return Results.Created($"/api/v1/topics/{topic.Id}", new { topic.Id });
        });

        api.MapGet("/episodes", async (IAppDb db, Guid? channelId, EpisodeStatus? status, int? take, CancellationToken ct) => Results.Json(await db.Episodes.AsNoTracking()
            .Where(e => (channelId == null || e.ChannelId == channelId) && (status == null || e.Status == status)).OrderByDescending(e => e.CreatedAt).Take(Math.Clamp(take ?? 50, 1, 200))
            .Select(e => new { e.Id, e.Title, Channel = e.Channel!.Name, e.Status, e.PublishAt, e.UsedSimulation, e.CreatedAt }).ToListAsync(ct), Json.Options));

        api.MapGet("/episodes/{id:guid}", async (Guid id, IAppDb db, CancellationToken ct) =>
        {
            var e = await db.Episodes.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Id, x.Title, x.Angle, x.Status, x.PublishAt, x.UsedSimulation, Channel = x.Channel!.Name }).FirstOrDefaultAsync(ct);
            if (e is null) return Results.NotFound();
            var steps = await db.Steps.AsNoTracking().Where(s => s.Workflow!.EpisodeId == id).OrderBy(s => s.CreatedAt).Select(s => new { s.Id, s.Type, s.Revision, s.Status, s.Attempts, s.Error, s.StartedAt, s.FinishedAt }).ToListAsync(ct);
            return Results.Json(new { Episode = e, Steps = steps }, Json.Options);
        });

        api.MapPost("/episodes", async (NewEpisode body, EpisodeService episodes, CancellationToken ct) =>
        {
            var e = await episodes.CreateAsync(body.TopicId, body.ChannelId, body.ProgramId, body.PublishAt, ct);
            return Results.Created($"/api/v1/episodes/{e.Id}", new { e.Id });
        });
    }
}
