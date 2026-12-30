# Configuração

Todas as chaves ficam no `.env`, que o git ignora. Depois de o alterares, corre `docker compose up -d`.

## Modelos de texto

Com o Gemini basta pôr a `GEMINI_API_KEY`: no arranque, os agentes que ainda estejam no modelo simulado passam para o `gemini-3.8-flash`. Se esse modelo estiver sobrecarregado ou esgotar o dia, responde o `gemini-3.5-flash-lite`, que fica de reserva. Os preços ficam registados em Modelos de IA e convém confirmá-los.

No nível gratuito, o limite do modelo principal ronda os 20 pedidos por dia e cada vídeo faz pelo menos 6. Para vários vídeos por dia, ativa a faturação na Google com um limite de gasto.

 Para os outros fornecedores:

Basta uma chave: `OPENAI_API_KEY`, `XAI_API_KEY`, `ANTHROPIC_API_KEY` ou `GEMINI_API_KEY`.

1. Em **Modelos de IA**, adiciona o modelo com o nome exato que o fornecedor usa e o preço por milhão de tokens. Os custos e os orçamentos são calculados com esse preço.
2. Em **Agentes**, escolhe esse modelo para cada agente. Enquanto um agente usar o simulado, os episódios dele não podem ser publicados.
3. Em **Definições** e em cada programa, confirma os limites de gasto. O limite é verificado antes de cada pedido.

## YouTube

1. Na Google Cloud, cria um projeto e ativa a YouTube Data API v3 e a YouTube Analytics API.
2. Configura o ecrã de consentimento e cria uma credencial OAuth do tipo aplicação Web.
3. Como endereço de retorno, usa `http://localhost:8080/contas/retorno` (com a tua `WEB_PORT`), ou o teu domínio com HTTPS.
4. Põe `YOUTUBE_CLIENT_ID` e `YOUTUBE_CLIENT_SECRET` no `.env`.
5. Em **Contas YouTube**, liga cada canal. Os 19 canais têm de existir no YouTube.
6. Quando quiseres publicar mesmo, muda `PUBLISHING_MODE` para `YouTube`.

Antes disso, há três coisas a saber:

- **Vídeos bloqueados em privado.** O YouTube mantém privados os vídeos enviados por projetos de API criados depois de 28 de julho de 2020 que não passaram na [auditoria](https://developers.google.com/youtube/v3/docs/videos/insert). Pede a auditoria cedo.
- **Ligação que caduca.** Com o ecrã de consentimento em modo de teste, a Google expira a autorização ao fim de 7 dias.
- **Quota.** Confirma na Google Cloud quantos envios por dia o teu projeto permite antes de ativar mais canais.

## Cenas geradas por IA

É opcional. Sem GPU, as cenas pedidas ao gerador ficam no estúdio e o episódio leva um aviso.

Numa máquina com GPU NVIDIA de 24 GB ou mais e o NVIDIA Container Toolkit:

```bash
# no .env: INFERENCE_URL=http://inference:8000
docker compose --profile gpu up -d --build
```

O modelo é descarregado no primeiro pedido e ocupa dezenas de gigabytes. Se a GPU estiver noutra máquina, usa HTTPS e a mesma `INFERENCE_KEY` nos dois lados.

## Pôr na internet

O dashboard e o RabbitMQ só aceitam ligações da própria máquina. Para acesso externo, põe à frente um proxy com HTTPS, por exemplo o Caddy, a apontar para `127.0.0.1:8080`, e define `PROXY_TRUSTED=true`. Não uses essa opção sem proxy, porque permitiria falsificar o endereço de quem acede.

## Cópias de segurança

```bash
infrastructure/copia-de-seguranca.sh /caminho/das/copias
```

Guarda também o `.env`, num sítio diferente. Sem a `ENCRYPTION_KEY`, as ligações ao YouTube têm de ser refeitas.
