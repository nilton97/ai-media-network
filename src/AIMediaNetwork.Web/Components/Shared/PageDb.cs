using AIMediaNetwork.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace AIMediaNetwork.Web.Components.Shared;

/// <summary>Contexto de leitura dos componentes. É transitório porque o menu e a página carregam ao mesmo tempo.</summary>
public class PageDb(DbContextOptions<AppDb> options) : AppDb(options);
