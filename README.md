# Agend.AI v2

Plataforma multi-tenant de agendamento e gestão operacional para clínicas, construída com **.NET 10 LTS**, **EF Core 10**, **PostgreSQL 16**, **React + TanStack Query** e **Expo (React Native)**.

## Stack principal

- **Backend (`api/`):** .NET 10, ASP.NET Core, EF Core 10, FluentValidation, Serilog, OpenAPI + Scalar, xUnit + Testcontainers.
- **Web (`web/`):** React, TypeScript, Vite, Tailwind CSS, TanStack Query, FullCalendar, Radix UI.
- **Mobile (`mobile/`):** Expo, React Native, TypeScript, Expo Router *(port previsto no Marco 5)*.
- **Automação opcional (`n8n/`):** Workflows Telegram via API Key sob Docker Compose profile `chatbot`.

## Como rodar localmente

1. Copie `.env.example` para `.env` e ajuste as variáveis locais.
2. Suba banco, API e Web:
   ```bash
   npm run up
   ```
3. Endpoints úteis em desenvolvimento:
   - **Web:** `http://localhost:5173`
   - **API (Scalar OpenAPI):** `http://localhost:5000/scalar/v1`
   - **OpenAPI JSON:** `http://localhost:5000/openapi/v1.json`
   - **Health Checks:** `http://localhost:5000/health/live` e `http://localhost:5000/health/ready`
   - **Automação n8n (opcional):** `npm run chatbot:up` → `http://localhost:5678`

## Scripts disponíveis (`package.json` raiz)

### Ambiente Docker
| Comando | Descrição |
|---|---|
| `npm run up` | Constrói e sobe os serviços principais (`db`, `api` e `web`) em primeiro plano com hot reload. |
| `npm run up:d` | Constrói e sobe os serviços principais em segundo plano (*detached*). |
| `npm run down` | Para e remove os contêineres da stack (preservando os volumes nomeados). |
| `npm run logs:api` | Acompanha em tempo real os logs estruturados (Serilog) da API. |

### Automação (`n8n` / Chatbot)
| Comando | Descrição |
|---|---|
| `npm run chatbot:up` | Sobe sob demanda o contêiner do `n8n` (profile `chatbot`) em segundo plano. |
| `npm run chatbot:down` | Para o contêiner do `n8n` sem afetar `db`, `api` e `web`. |
| `npm run n8n:export` | Exporta todos os workflows salvos no `n8n` como arquivos individuais em `n8n/workflows/` para versionamento no Git. |
| `npm run n8n:import` | Importa os workflows versionados de `n8n/workflows/` para a instância local do `n8n`. |

### Backend (`.NET 10` + `EF Core 10`)
| Comando | Descrição |
|---|---|
| `npm run api:build` | Compila a solução `AgendAi.slnx` dentro do contêiner da API. |
| `npm run api:test:unit` | Executa os testes unitários de domínio (`AgendAi.Domain.Tests`) dentro do contêiner da API. |
| `npm run api:test:integration` | Executa os testes de integração com **Testcontainers PostgreSQL** (`AgendAi.Integration.Tests`) no host, isolando artefatos em `api/.artifacts-win` para não conflitar com o contêiner Linux. |
| `npm run api:db:update` | Aplica as migrations pendentes do EF Core no banco PostgreSQL via contêiner `api`. |
| `npm run api:migration:add -- NomeDaMigration` | Cria uma nova migration do EF Core em `AgendAi.Infrastructure` (informe o nome após `--`). |

### Web & Mobile
| Comando | Descrição |
|---|---|
| `npm run web:lint` | Executa o ESLint no projeto React em `web/`. |
| `npm run web:build` | Executa a checagem TypeScript e o build de produção Vite em `web/`. |
| `npm run mobile:typecheck` | Executa a checagem de tipos TypeScript (`tsc --noEmit`) no aplicativo Expo em `mobile/`. |

## Documentação

- Blueprint arquitetural completo: [`docs/agendai-blueprint.md`](docs/agendai-blueprint.md)