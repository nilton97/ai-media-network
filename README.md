# AI Media Network

Rede de canais do YouTube em português, com personagens virtuais, produzida por um conjunto de agentes e aprovada por uma pessoa. Um tema entra, é investigado e verificado, vira guião, passa pela tua aprovação, é produzido em vídeo num estúdio 3D próprio, passa por controlo de qualidade, volta a passar por ti e só depois é publicado.

São 19 nichos com um canal cada, agrupados em 8 marcas. Os 6 canais da primeira vaga começam ativos.

## Arrancar

Precisas de Docker com Compose e cerca de 10 GB livres.

Linux e macOS:

```bash
git clone https://github.com/nilton97/ai-media-network.git
cd ai-media-network
infrastructure/gerar-env.sh o-teu-email@exemplo.pt
docker compose up -d --build
```

Abre http://localhost:8080, ou a porta que está em `WEB_PORT`, e entra com o teu email e com a palavra-passe que ficou em `ADMIN_PASSWORD`, no ficheiro `.env`.

Windows, no PowerShell:

```powershell
git clone https://github.com/nilton97/ai-media-network.git
cd ai-media-network
powershell -ExecutionPolicy Bypass -File infrastructure\gerar-env.ps1 o-teu-email@exemplo.pt
docker compose up -d --build
```

Este script procura portas livres e diz-te o endereço a abrir.

## O primeiro episódio

1. Em **Nichos**, põe os feeds RSS das fontes em que confias. Também podes criar um tema à mão em **Tendências**, com as ligações das fontes.
2. Escolhe um tema e cria o episódio.
3. Quando o guião estiver pronto, aparece em **Aprovações**. Lê, corrige e escreve a tua perspetiva: são pedidos pelo menos 80 caracteres teus.
4. O vídeo é produzido e volta a **Aprovações**.
5. Depois de aprovado, segue para a grelha.

Sem chaves de IA, os agentes usam um **modelo simulado**. Serve para experimentar o percurso, fica assinalado no dashboard e os episódios que passam por ele nunca podem ser publicados. Para produzir a sério, segue a [configuração](docs/configuracao.md).

## Estado

| Parte | Estado |
|---|---|
| Workflow, filas, novas tentativas, aprovações, grelha, custos | Feito e testado com PostgreSQL e RabbitMQ reais |
| Dashboard e API | Feitos e testados num browser |
| Vozes, estúdio 3D, montagem, legendas e controlo de qualidade | Feitos; um episódio percorreu tudo até ao vídeo final |
| Publicação e estatísticas do YouTube | Escritas segundo a documentação. **Por testar com uma conta real** |
| OpenAI, xAI, Anthropic e Gemini | Escritos segundo a documentação. **Por testar com chaves reais** |
| Cenas geradas por IA com Wan 2.2 | Fila e API testadas com um motor falso. **O modelo nunca correu numa GPU** |

As restantes limitações estão em [docs/limitacoes.md](docs/limitacoes.md).

## Documentação

- [Configuração](docs/configuracao.md): chaves, YouTube, GPU, HTTPS e cópias de segurança
- [Arquitetura](docs/arquitetura.md): serviços, workflow, dados e segurança
- [Decisões](docs/decisoes.md): o que foi escolhido, porquê e o que ficou diferente do plano
- [API](docs/api.md)
- [Limitações e próximos passos](docs/limitacoes.md)

## Desenvolver

```bash
dotnet build AIMediaNetwork.slnx
AMN_TEST_DATABASE="Host=localhost;Username=postgres;Password=postgres" dotnet test AIMediaNetwork.slnx
(cd ai-services/media-processing && python -m pytest)
(cd ai-services/inference && python -m pytest)
```

Os testes de integração criam uma base de dados nova por teste, por isso o utilizador precisa de permissão para criar bases.
