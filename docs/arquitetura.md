# Arquitetura

```mermaid
flowchart LR
  U[Dashboard e API<br/>Blazor, .NET 10] --> P[(PostgreSQL)]
  W[Workers<br/>.NET 10] --> P
  P -- outbox --> R[RabbitMQ]
  R --> W
  R -- media.render --> M[Produção de vídeo<br/>Python, Blender, Kokoro, FFmpeg]
  M -- media.results --> R
  M -. opcional .-> G[Geração de vídeo<br/>Wan 2.2 em GPU]
  M --> F[(Ficheiros)]
  U --> F
  W --> F
  W --> Y[YouTube]
  W --> L[Modelos de texto]
```

O .NET é um monólito modular com dois processos, a Web e os Workers. O Python só faz o que exige Blender, voz e GPU, e nunca toca na base de dados.

## Projetos

| Projeto | Responsabilidade |
|---|---|
| `Domain` | Entidades e regras, sem dependências |
| `Application` | Workflow, agentes, custos, aprovações, grelha |
| `Infrastructure` | PostgreSQL, migrações, RabbitMQ, ficheiros, cifra |
| `AI` | OpenAI, xAI, Anthropic, Gemini e o modelo simulado |
| `Integrations` | YouTube, feeds RSS e leitura de páginas |
| `API`, `Web`, `Workers` | Entradas da aplicação |

Os testes de arquitetura impedem dependências no sentido errado.

## Percurso de um episódio

Investigação → Fact-checking → Planeamento → Diálogo → Guião → Factos do guião → **Aprovação do guião** → Storyboard → Produção → Controlo de qualidade → **Aprovação do vídeo** → Publicação

- O estado vive no PostgreSQL. O RabbitMQ só avisa que há trabalho.
- A mudança de estado e a mensagem são gravadas na mesma transação (outbox), por isso nenhuma se perde sem a outra.
- Cada etapa é reclamada com um prazo e um código. Se o processo morrer, o prazo acaba e outro pega nela. Uma resposta atrasada com um código antigo é ignorada.
- As falhas temporárias são repetidas com espera crescente. Ao fim das tentativas, o episódio para e pode ser retomado no dashboard.
- Pedir uma correção recua para a etapa escolhida e cria uma revisão nova. As anteriores ficam guardadas.
- Uma afirmação sem prova na fonte não passa. Alguns nichos exigem duas fontes independentes.
- Antes de voltar a enviar um vídeo, o publicador procura-o no canal por um marcador próprio, para não o duplicar.

## Produção de vídeo

As personagens e o cenário são modelados em código no Blender e renderizados uma vez por marca, em camadas (corpo, olhos, bocas, mãos). Cada episódio é montado a partir dessas camadas, com a boca sincronizada pelos fonemas. Um vídeo de 32 segundos demorou 100 segundos em dois núcleos sem GPU.

O tema FutureVerse vem pronto no repositório. Os outros são renderizados no primeiro episódio de cada marca, o que pode passar de 20 minutos, e ficam guardados.

## Segurança

- Palavras-passe com PBKDF2. Tokens do YouTube cifrados com AES-GCM, com a chave fora da base de dados.
- As chaves dos fornecedores vêm do ambiente e nunca chegam ao browser.
- Cinco políticas de acesso por papel; aprovar é separado de produzir.
- Formulários protegidos contra CSRF, limites de pedidos na entrada e na API, CSP sem scripts externos.
- A leitura de páginas recusa endereços privados e volta a verificá-los em cada redirecionamento.
- O texto das fontes é tratado como dados. As instruções que lá venham não alteram o que o agente faz, e nenhum agente publica sozinho.
- As ações ficam registadas em Auditoria.
