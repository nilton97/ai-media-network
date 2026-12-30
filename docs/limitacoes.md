# Limitações e próximos passos

## Por validar

- **YouTube**: envio, agendamento, legendas, miniatura e estatísticas nunca correram contra uma conta real.
- **Fornecedores de IA**: os quatro clientes nunca correram com chaves reais. A qualidade dos guiões ainda não foi avaliada, porque o modelo simulado só reorganiza o texto da fonte.
- **Wan 2.2**: o código de geração nunca correu numa GPU.
- **Carga**: um episódio de cada vez foi testado. Não há medições com vários canais em simultâneo.

## Limitações conhecidas

- As vozes em português são **brasileiras**. Um canal com voz de Portugal precisa de outro motor ou de um serviço pago.
- As traduções para outras línguas dependem de um modelo real. O áudio só existe em português; a dobragem fica a cargo da funcionalidade automática do YouTube, se o canal a tiver.
- Sete nichos começam sem fontes. As sugeridas nos outros são sobretudo em inglês; confirma os termos de cada uma.
- A tendência é escolhida pelas notícias dos últimos 7 dias dessas fontes, e não por pesquisas no Google ou no YouTube.
- As marcas têm cores e cenários próprios, mas partilham as formas das personagens.
- A fila do serviço de GPU vive em memória. Se reiniciar a meio, a cena fica no estúdio.
- Os vídeos antigos não são apagados automaticamente. Vigia o espaço em disco.

## Monetização

O sistema não a pode garantir. A aceitação no Programa de Parceiros é uma decisão do YouTube, e a política sobre [conteúdo não autêntico](https://support.google.com/youtube/answer/1311392) visa vídeos repetitivos ou feitos em série. Por isso o sistema verifica as fontes, recusa guiões parecidos com os anteriores e pede sempre a tua aprovação. No modo de um clique a tua opinião é opcional, mas usá-la reduz este risco. Ainda assim, publicar em 19 canais ao mesmo tempo aumenta o risco; começar com um ou dois é mais seguro.

O canal infantil tem regras próprias: os vídeos têm de ser declarados como feitos para crianças, o que limita os anúncios e desativa os comentários.

## Próximos passos

1. Ligar um modelo de texto e avaliar dez guiões do FutureVerse.
2. Pedir a auditoria da API do YouTube e publicar um vídeo privado de teste.
3. Escolher a voz definitiva.
4. Avaliar o Wan numa GPU alugada, com limite de gasto.
5. Limpeza automática de ficheiros antigos.
6. Ativar as vagas 2 e 3 conforme os resultados.
