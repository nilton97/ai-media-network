using AIMediaNetwork.Application.Agents;
using AIMediaNetwork.Application.Services;
using AIMediaNetwork.Application.Workflow;
using Microsoft.Extensions.DependencyInjection;

namespace AIMediaNetwork.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<WorkflowEngine>().AddScoped<StepProcessor>().AddScoped<AgentRunner>().AddScoped<CostService>();
        services.AddScoped<EpisodeService>().AddScoped<ApprovalService>().AddScoped<SchedulingService>().AddScoped<TrendService>().AddScoped<TopicService>();
        services.AddScoped<SlotPlanner>().AddScoped<QuickVideoService>().AddScoped<RenderResultService>().AddScoped<AnalyticsService>();
        services.AddScoped<IStepHandler, ResearchStep>().AddScoped<IStepHandler, FactCheckStep>().AddScoped<IStepHandler, EditorialPlanStep>()
            .AddScoped<IStepHandler, DialogueStep>().AddScoped<IStepHandler, ScriptStep>().AddScoped<IStepHandler, ScriptFactCheckStep>()
            .AddScoped<IStepHandler, ScriptApprovalStep>().AddScoped<IStepHandler, StoryboardStep>().AddScoped<IStepHandler, ProductionStep>()
            .AddScoped<IStepHandler, QualityStep>().AddScoped<IStepHandler, VideoApprovalStep>().AddScoped<IStepHandler, PublishStep>();
        return services;
    }
}
