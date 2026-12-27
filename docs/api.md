# API

Base: `/api/v1`. Envia `Authorization: Bearer <API_KEY>`. A chave precisa de 32 caracteres ou mais; vazia, a API fica desligada. O limite é de 120 pedidos por minuto por endereço.

A API não aprova nem publica. Isso só se faz no dashboard, por uma pessoa.

| Método | Caminho | Para quê |
|---|---|---|
| GET | `/channels` | Canais |
| GET | `/topics?nicheId=&status=&take=` | Temas |
| POST | `/topics` | Criar um tema |
| GET | `/episodes?channelId=&status=&take=` | Episódios |
| GET | `/episodes/{id}` | Episódio e etapas |
| POST | `/episodes` | Iniciar um episódio |

```bash
curl -X POST http://localhost:8080/api/v1/topics \
  -H "Authorization: Bearer $API_KEY" -H "Content-Type: application/json" \
  -d '{"nicheId":"…","title":"…","summary":"…","sourceUrls":["https://…"]}'
```

`POST /episodes` recebe `topicId`, `channelId`, `programId` e, se quiseres, `publishAt`.
