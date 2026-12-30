# Decisões

## O que ficou diferente do plano inicial

| Previsto | Feito | Porquê | Quando rever |
|---|---|---|---|
| Quartz.NET | Agendador próprio sobre PostgreSQL, com Cronos | Os horários já vivem na base de dados e mudam no dashboard | Dependências entre tarefas agendadas |
| Redis | Não usado | Não há nada que precise dele com esta carga | Várias instâncias da Web |
| SeaweedFS ou S3 | Volume de ficheiros atrás de `IObjectStorage` | Um só servidor | Produção em mais de uma máquina |
| JWT | Cookie no dashboard e chave na API | Não há clientes externos com utilizadores próprios | Aplicação móvel ou parceiros |
| MudBlazor | HTML e CSS próprios, desenhados no servidor | Páginas mais leves e sem ligação permanente | Edição mais interativa |
| Projeto .NET `MediaEngine` | Contratos em `Application` e produção em Python | O projeto ficaria só com tipos | Se surgir lógica de vídeo em .NET |
| OpenAPI | [Página escrita](api.md) | São 6 operações | API pública |

## Outras escolhas

**Workflow próprio em vez de um motor externo.** São 12 etapas fixas. As regras de recuo e aprovação são poucas e estão cobertas por testes.

**Passos deterministas em vez de agentes livres.** Cada agente recebe dados definidos, responde num formato validado e não escolhe o passo seguinte.

**Personagens em camadas em vez de vídeo gerado.** Dá sempre a mesma personagem, sem custo por minuto e sem GPU. A geração por IA fica para cenas de apoio.

**Um clique e uma aprovação.** O botão Criar vídeo dispensa a aprovação do guião, para o uso diário ser simples. A revisão factual mantém-se, os números sem fonte aparecem no ecrã de aprovação e nada é publicado sem uma pessoa ver o vídeo. Perde-se a perspetiva obrigatória do autor, que passou a opcional e que ajuda na monetização.

**Migrações em SQL.** São legíveis e correm sob um bloqueio, para a Web e os Workers poderem arrancar juntos.

**Vozes Kokoro.** A licença Apache 2.0 permite uso comercial e correm em CPU. As vozes portuguesas disponíveis são brasileiras.

**Modelo simulado assinalado.** O episódio fica marcado para sempre e o publicador recusa-o.
