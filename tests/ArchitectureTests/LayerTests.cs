using System.Reflection;
using AIMediaNetwork.Application.Workflow;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.ArchitectureTests;

public class LayerTests
{
    private static string[] References(Assembly assembly) => assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(n => n.StartsWith("AIMediaNetwork")).Order().ToArray();

    [Fact]
    public void O_dominio_nao_depende_de_ninguem()
    {
        Assert.Empty(References(typeof(Episode).Assembly));
        Assert.DoesNotContain(typeof(Episode).Assembly.GetReferencedAssemblies(), a => a.Name!.Contains("EntityFramework") || a.Name.Contains("AspNetCore"));
    }

    [Fact]
    public void A_aplicacao_so_conhece_o_dominio()
    {
        Assert.Equal(["AIMediaNetwork.Domain"], References(typeof(WorkflowEngine).Assembly));
        Assert.DoesNotContain(typeof(WorkflowEngine).Assembly.GetReferencedAssemblies(), a => a.Name!.Contains("Npgsql") || a.Name.Contains("RabbitMQ"));
    }

    [Fact]
    public void Os_adaptadores_nao_dependem_uns_dos_outros()
    {
        foreach (var type in new[] { typeof(AI.SimulatedModel), typeof(Integrations.YouTubeClient), typeof(API.ApiEndpoints) })
            Assert.DoesNotContain(References(type.Assembly), r => r is not ("AIMediaNetwork.Domain" or "AIMediaNetwork.Application"));
    }

    /// <summary>Uma coluna que só existe no EF Core costuma ser uma relação mal ligada.</summary>
    [Fact]
    public void O_modelo_de_dados_nao_tem_colunas_escondidas()
    {
        using var db = new AppDb(new DbContextOptionsBuilder<AppDb>().UseNpgsql("Host=x").Options);
        Assert.Empty(db.Model.GetEntityTypes().SelectMany(e => e.GetProperties()).Where(p => p.IsShadowProperty()).Select(p => $"{p.DeclaringType.DisplayName()}.{p.Name}"));
    }

    [Fact]
    public void Cada_etapa_tem_exatamente_um_executor()
    {
        var handlers = typeof(IStepHandler).Assembly.GetTypes().Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IStepHandler).IsAssignableFrom(t)).ToList();
        Assert.Equal(Enum.GetValues<StepType>().Length, handlers.Count);
        Assert.Equal(Enum.GetValues<StepType>().Order(), WorkflowEngine.Flow.Order());
    }
}
