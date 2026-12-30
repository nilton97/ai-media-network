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

## Fazer um vídeo

1. Em **Criar vídeo**, escolhe o canal e carrega no botão. Podes juntar a tua opinião, se quiseres que entre no guião.
2. O sistema procura as notícias do nicho, escolhe a melhor que consiga ler, confirma os factos, escreve o guião e faz o vídeo.
3. Quando aparecer **Pronto para veres**, vê o vídeo e aprova-o, ou pede uma mudança.
4. Depois de aprovado, a página dá-te o vídeo, a miniatura, as legendas, o título e a descrição para pôres no YouTube. Com a publicação automática ligada, esse passo desaparece.

Doze nichos já trazem fontes. Os outros sete (desporto, dinheiro e celebridades) precisam que as escolhas em Avançado, Nichos.

Com `GEMINI_API_KEY` no `.env`, os agentes passam a usar o Gemini no arranque. Para outros fornecedores, vê a [configuração](docs/configuracao.md). Sem chave, é usado um **modelo simulado**: serve para experimentar e os vídeos dele nunca podem ser publicados.

O caminho com aprovação também do guião continua em Avançado, Tendências.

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
