# Blueprint Arquitetural — Agend.AI v2

> **Objetivo do projeto:** evoluir o Agend.AI para um **repositório novo e limpo (`agendai-v2`)** de portfólio nível Pleno/Sênior, escrito em **.NET 10 LTS + EF Core 10 + React (TanStack Query) + Expo**, 100% executável via `docker compose up`, com fonte única de verdade da agenda no PostgreSQL e ganchos arquiteturais prontos para futura comercialização — sem complexidade comercial ou infraestrutura morta prematura.

---

## 1. Resumo Executivo e Decisões Consolidadas

| Eixo | Decisão fechada para o Agend.AI v2 |
|---|---|
| **Estratégia de repositório** | Novo repositório limpo (`agendai-v2`), preservando o repositório v1 como histórico do MVP acadêmico. |
| **Escopo do monorepo** | Monorepo completo: `api/` (.NET 10), `web/` (React Web), `mobile/` (Expo portado do v1), `n8n/` (workflows opcionais) e `.github/` (CI). |
| **Backend & ORM** | **.NET 10 LTS** + **EF Core 10** (`Npgsql.EntityFrameworkCore.PostgreSQL`), substituindo .NET 8 + NHibernate. |
| **Arquitetura Backend** | Clean Architecture / DDD com Handlers explícitos (sem MediatR), `Result<T>` tipado, `FluentValidation`, OpenAPI nativo + Scalar UI e `SaveChangesInterceptor` de auditoria. |
| **Chaves & Multi-tenancy** | PK única **UUID v7** (`Guid.CreateVersion7()`) + **FKs compostas `(clinica_id, id)`** no PostgreSQL + **Global Query Filters** no `AgendAiDbContext`. |
| **Ciclo de vida & LGPD** | Modelo híbrido: `DELETE` físico em efêmeros; `ativo` / `desativado_em` em catálogos e cadastros; imutabilidade por status em `agendamentos`; **anonimização irreversível** (`anonimizado_em`) em `clientes`. |
| **Auditoria** | Schema dedicado `auditoria` com tabela única **`auditoria.registros`** (`tipo_alteracao` `'I'`/`'U'`/`'D'`, `data_auditoria`, `usuario_auditoria`, diffs em `JSONB`), alimentada via **`AuditoriaSaveChangesInterceptor`**. |
| **Agenda & Google Calendar** | **PostgreSQL 100% fonte única de verdade**; sincronização com Google Calendar removida do v2 (opcionalmente oferecendo apenas feed `.ics` somente leitura). |
| **Indisponibilidades** | Tabela `indisponibilidades` guardando a regra (`inicio`, `fim`, `frequencia`, `repetir_ate`) com expansão das ocorrências no domínio em C# dentro da janela consultada. |
| **Chatbot / Automação** | **API Keys dedicadas por clínica** (`chaves_integracao` com hash + escopos restritos, substituindo o JWT anual) + `n8n` local sob `profiles: ["automation"]` e guia opcional de **Tailscale Funnel** para conectar o Telegram sem VM OCI. |
| **Autenticação humana** | **JWT simples** (ex.: 8h) + **`versao_token`** em `usuarios` (invalidação imediata em troca/reset de senha ou desativação) + **`deve_trocar_senha`** obrigatório no 1º login + login por **slug** (`/:codigoClinica/login` no `web/`) + Rate Limiting. Sem Refresh Token e sem servidor de e-mail. |
| **Regras de Domínio v2** | **Pagamento desacoplado** do status clínico; **timezone IANA** explícito por clínica (`America/Sao_Paulo` padrão); reagendamento atualizando o agendamento com registro automático em `auditoria.registros`. |
| **Qualidade & Observabilidade** | `xUnit` (unitários de domínio + integração HTTP com `WebApplicationFactory` e `Testcontainers`), GitHub Actions CI (`api`, `web`, `mobile`), Serilog estruturado (`CorrelationId`, `ClinicaId`), Health Checks (`/health/live`, `/health/ready`) e seed idempotente em `Development`. |
| **Idempotência & Concorrência** | Tabela transversal `public.chaves_idempotencia` + filtro `[Idempotent]` (`INSERT ... ON CONFLICT DO NOTHING`), `pg_advisory_xact_lock` por profissional (agenda × indisponibilidade), concorrência otimista nativa com `xmin` (`IsRowVersion()`) e tratamento de SQLSTATE `23P01` / `23505`. |
| **Web & Mobile** | **Web CRM completo** em `web/` com TanStack Query (Agenda completa, Clientes + LGPD, Procedimentos/Especialidades, Usuários/Reset de senha, Configurações/Horários/API Keys/Auditoria) + **Mobile portado** para os novos contratos. |

---

## 2. Arquitetura do Sistema e Topologia Docker

### Fluxo de Comunicação

```mermaid
flowchart LR
    Web["Web SPA em web/ (React + TanStack Query)"] -->|HTTPS / JWT| Api["API .NET 10 (Clean Arch + EF Core 10)"]
    Mobile["App Mobile em mobile/ (Expo + SecureStore)"] -->|HTTPS / JWT| Api
    Telegram["Telegram Bot API"] -->|HTTPS via Tailscale Funnel| N8n["n8n Local (Profile automation)"]
    N8n -->|http://api:5000 / X-Api-Key| Api

    Api -->|EF Core 10 + GiST + SaveChangesInterceptor| Db[("PostgreSQL 16 (public + auditoria)")]
```

### Topologia `docker-compose.yml` (execução standalone)

Quem clonar o repositório `agendai-v2` e copiar `.env.example` para `.env` sobe toda a aplicação com um único `docker compose up --build`:

| Serviço | Imagem / Build | Portas | Perfil / Rede | Responsabilidade |
|---|---|---|---|---|
| `db` | `postgres:16-alpine` | `5432` (dev) | padrão / `db_net` | Banco principal (`public` + `auditoria`) com `healthcheck` (`pg_isready`). |
| `api` | `api/Dockerfile` (multi-stage; target `dev` no compose) | `5000` | padrão / `db_net`, `app_net` | Aguarda `db` saudável (`service_healthy`), aplica EF Migrations + Seed em `Development` e expõe API, Scalar (`/scalar/v1`) e `/health/*`. |
| `web` | `web/Dockerfile` | `5173` | padrão / `app_net` | SPA React via Vite com proxy `/api` apontando para `http://api:5000`. |
| `n8n` | `docker.n8n.io/n8nio/n8n` (versão fixada) | `5678` | `automation` / `app_net` | Opcional (`docker compose --profile automation up`). Não participa da `db_net` e conversa com a API pela rede `app_net` usando `X-Api-Key`. |

### Integração do Telegram com n8n local via Tailscale Funnel (opcional)

- No v1, o webhook do Telegram exigia uma VM externa (OCI) por precisar de URL pública HTTPS.
- No v2, o fluxo padrão roda `n8n` localmente no Compose dentro de `app_net` (`http://api:5000`). Quando você quiser testar o bot do Telegram ao vivo, basta expor apenas `/webhook` e `/webhook-test` da porta `5678` via **`tailscale funnel`** (que publica HTTPS válido sem abrir porta no roteador, mantendo o editor do n8n restrito a `localhost:5678`), definir `WEBHOOK_URL=https://<sua-maquina>.<sua-tailnet>.ts.net/` no `.env` e usar um bot de desenvolvimento dedicado no `@BotFather`.

---

## 3. Estrutura de Diretórios do Novo Monorepo (`agendai-v2/`)

```text
agendai-v2/
├── .github/
│   └── workflows/
│       └── ci.yml
├── .env.example
├── docker-compose.yml
├── docker-compose.prod.yml
├── README.md
├── docs/
│   ├── adr/                                     # Architecture Decision Records (UUID v7, Auditoria, LGPD, Native Agenda)
│   └── contratos-http.md
├── api/
│   ├── AgendAi.slnx
│   ├── Dockerfile
│   ├── src/
│   │   ├── AgendAi.Domain/
│   │   │   ├── Common/                          # Entity, AggregateRoot, Result, Error
│   │   │   ├── Clinicas/                        # Clinica, HorarioFuncionamento, Especialidade
│   │   │   ├── Usuarios/                        # Usuario, Profissional, ChaveIntegracao
│   │   │   ├── Catalogo/                        # Procedimento, ProfissionalProcedimento
│   │   │   ├── Clientes/                        # Cliente (com anonimização LGPD)
│   │   │   └── Agenda/                          # Agendamento, Indisponibilidade, MotorDisponibilidade
│   │   ├── AgendAi.Application/
│   │   │   ├── Abstractions/                    # IUnitOfWork, ICurrentUser, IClock
│   │   │   ├── Auth/                            # Login, AlterarSenhaObrigatoria, Logout, MeuPerfil
│   │   │   ├── Clinicas/                        # Resolver, Registrar, AtualizarClinica, Horarios, ApiKeys, Auditoria
│   │   │   ├── Catalogo/                        # Especialidades, Procedimentos, MeusProcedimentos
│   │   │   ├── Usuarios/                        # CriarUsuario, ResetarSenha, ListarProfissionais, AtualizarUsuario
│   │   │   ├── Clientes/                        # ResolverCliente, CrudClientes, AnonimizarCliente
│   │   │   ├── Agenda/                          # ConsultarAgenda, Disponibilidade, Indisponibilidades, Agendamentos, Ics
│   │   │   └── Overview/                        # ConsultarOverview, ResumoReceitas
│   │   ├── AgendAi.Infrastructure/
│   │   │   ├── Persistence/
│   │   │   │   ├── AgendAiDbContext.cs          # Global Query Filters
│   │   │   │   ├── Interceptors/
│   │   │   │   │   └── AuditoriaSaveChangesInterceptor.cs
│   │   │   │   ├── Configurations/              # IEntityTypeConfiguration<T> (13 tabelas + xmin IsRowVersion)
│   │   │   │   ├── PostgresExceptionMapper.cs   # Traduz SQLSTATE 23P01/23505 e DbUpdateConcurrencyException
│   │   │   │   ├── Migrations/                  # Migrations versionadas EF Core 10
│   │   │   │   └── Seed/                        # DatabaseSeeder idempotente (Development)
│   │   │   ├── Auth/                            # JwtService, PasswordHasher, ApiKeyHasher
│   │   │   └── DependencyInjection.cs
│   │   └── AgendAi.API/
│   │       ├── Auth/                            # CurrentUser, ApiKeyAuthenticationHandler, TokenVersionValidation, Policies
│   │       ├── Filters/                         # IdempotentFilter (public.chaves_idempotencia)
│   │       ├── Controllers/                     # Thin controllers mapeando Result<T> -> HTTP / ProblemDetails
│   │       ├── Middleware/                      # CorrelationIdMiddleware, GlobalExceptionHandler
│   │       ├── Extensions/                      # RateLimiting, HealthChecks, OpenApi/Scalar, Serilog
│   │       └── Program.cs
│   └── tests/
│       ├── AgendAi.Domain.Tests/                # Testes unitários puros (xUnit)
│       └── AgendAi.Integration.Tests/           # WebApplicationFactory + Testcontainers PostgreSQL
├── web/                                         # Web CRM (React + TypeScript + Vite + Tailwind + TanStack Query + FullCalendar)
│   ├── Dockerfile
│   ├── package.json
│   └── src/
│       ├── app/                                 # QueryClientProvider, AuthContext, Router (/:codigoClinica/login, /trocar-senha, /agenda, ...)
│       ├── lib/                                 # Cliente HTTP padronizado com ProblemDetails e tratamento de 401/403
│       └── features/                            # agenda, clientes, catalogo, usuarios, configuracoes, auditoria, auth
├── mobile/                                      # App Profissional Expo portado do v1
│   ├── app/
│   └── src/
│       ├── features/                            # auth (incluindo telas clinic/login e troca obrigatória de senha), home, agenda, ...
│       ├── services/                            # api.ts, session.ts (SecureStore)
│       └── tema/
└── n8n/
    ├── README.md                                # Guia de profile automation + Tailscale Funnel para Telegram
    └── workflows/                               # Fluxos Telegram/IA sanitizados consumindo X-Api-Key
```

---

## 4. Novo Modelo de Dados & DDL PostgreSQL Canônico (13 Tabelas: 12 em `public` + 1 em `auditoria`)

### Pilares do Modelo de Dados

1. **PK única UUID v7 (`UUID`):** gerada na aplicação via `Guid.CreateVersion7()` (.NET 10). Elimina o padrão dual-ID (`id` interno + `uuid` público) mantendo ordenação sequencial nos índices B-Tree do PostgreSQL.
2. **Isolamento multi-tenant no banco e no ORM:** todas as entidades pertencentes a uma clínica mantêm `UNIQUE (clinica_id, id)` e são referenciadas por **FKs compostas `(clinica_id, <entidade_id>)`**, impossibilitando relacionamento entre clínicas distintas mesmo em caso de erro de código. No EF Core, `AgendAiDbContext` aplica **Global Query Filters** automáticos por `clinica_id`.
3. **Estratégia híbrida de ciclo de vida:**
   - **Exclusão física (`DELETE`):** `horarios_funcionamento`, `indisponibilidades`.
   - **Inativação (`ativo` + `desativado_em`):** `clinicas`, `especialidades`, `usuarios`, `profissionais`, `procedimentos`, `profissional_procedimentos`, `chaves_integracao`.
   - **Imutabilidade por status:** `agendamentos` (não possui delete; registra transições e guarda snapshot de `duracao_minutos` e `valor_total`).
   - **Anonimização irreversível (LGPD):** `clientes` (`anonimizado_em`). Ao solicitar esquecimento, a API zera `telefone`, `cpf`, `email`, `id_telegram`, `data_nascimento`, `genero`, `observacoes_anamnese`, altera `nome` para `'Paciente anonimizado'` e preenche `anonimizado_em`, preservando os `agendamentos` e relatórios financeiros.
4. **Schema dedicado `auditoria` (`auditoria.registros`):** concentra o histórico de inserções (`I`), alterações (`U`, registrando apenas campos modificados) e exclusões (`D`) com `data_auditoria`, `usuario_auditoria`, `ator_tipo` e `correlation_id`, evitando duplicar 11 tabelas-clone nas migrations.

### Diagrama Entidade-Relacionamento (Núcleo de Negócio)

```mermaid
erDiagram
    CLINICAS ||--o{ HORARIOS_FUNCIONAMENTO : possui
    CLINICAS ||--o{ ESPECIALIDADES : oferece
    CLINICAS ||--o{ USUARIOS : contem
    CLINICAS ||--o{ PROCEDIMENTOS : cataloga
    CLINICAS ||--o{ CLIENTES : atende
    CLINICAS ||--o{ CHAVES_INTEGRACAO : autentica
    CLINICAS ||--o{ AUDITORIA_REGISTROS : registra

    USUARIOS ||--o| PROFISSIONAIS : vincula
    ESPECIALIDADES ||--o{ PROFISSIONAIS : classifica
    PROFISSIONAIS ||--o{ PROFISSIONAL_PROCEDIMENTOS : executa
    PROCEDIMENTOS ||--o{ PROFISSIONAL_PROCEDIMENTOS : compoe

    PROFISSIONAIS ||--o{ INDISPONIBILIDADES : bloqueia
    PROFISSIONAIS ||--o{ AGENDAMENTOS : realiza
    CLIENTES ||--o{ AGENDAMENTOS : agenda
    PROFISSIONAL_PROCEDIMENTOS ||--o{ AGENDAMENTOS : define
```

> **Nota sobre tabelas transversais:** `public.chaves_idempotencia` e `auditoria.registros` atuam como infraestrutura transversal da API e do ORM; por clareza visual, apenas `auditoria.registros` aparece vinculada às clínicas no diagrama acima.

### DDL PostgreSQL Completo (Referência Canônica para a `InitialMigration`)

> [!NOTE]
> Este DDL serve como especificação exata para configurar as entidades e `IEntityTypeConfiguration<T>` no EF Core 10 (incluindo schema `auditoria`, constraints `CHECK`, índices parciais e `EXCLUDE USING gist`, que serão gerados na `InitialMigration`).

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
CREATE SCHEMA IF NOT EXISTS auditoria;

-- 1. Clínicas (Tenant raiz)
CREATE TABLE public.clinicas (
    id UUID PRIMARY KEY,
    codigo_identificador VARCHAR(60) NOT NULL,
    nome VARCHAR(150) NOT NULL,
    cnpj VARCHAR(18),
    telefone VARCHAR(20),
    endereco TEXT,
    tipo_clinica VARCHAR(30) NOT NULL DEFAULT 'medica',
    timezone VARCHAR(64) NOT NULL DEFAULT 'America/Sao_Paulo',
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_clinicas_tipo CHECK (tipo_clinica IN ('medica', 'estetica', 'odontologica')),
    CONSTRAINT ck_clinicas_nome_nao_vazio CHECK (btrim(nome) <> ''),
    CONSTRAINT ck_clinicas_slug_valido CHECK (codigo_identificador ~ '^[a-z0-9]+(?:-[a-z0-9]+)*$'),
    CONSTRAINT ck_clinicas_cnpj_valido CHECK (
        cnpj IS NULL OR char_length(regexp_replace(cnpj, '[^0-9]', '', 'g')) = 14
    ),
    CONSTRAINT ck_clinicas_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    )
);

CREATE UNIQUE INDEX uq_clinicas_codigo_identificador ON public.clinicas (lower(codigo_identificador));
CREATE UNIQUE INDEX uq_clinicas_cnpj ON public.clinicas (regexp_replace(cnpj, '[^0-9]', '', 'g')) WHERE cnpj IS NOT NULL;

-- 2. Horários de Funcionamento (DELETE físico permitido)
CREATE TABLE public.horarios_funcionamento (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE CASCADE,
    dia_semana SMALLINT NOT NULL, -- 0=Dom ... 6=Sab
    hora_inicio TIME NOT NULL,
    hora_fim TIME NOT NULL,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_horarios_dia_semana CHECK (dia_semana BETWEEN 0 AND 6),
    CONSTRAINT ck_horarios_periodo CHECK (hora_inicio < hora_fim),
    CONSTRAINT uq_horarios_clinica_dia UNIQUE (clinica_id, dia_semana)
);

-- 3. Especialidades (Inativação lógica)
CREATE TABLE public.especialidades (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    nome VARCHAR(100) NOT NULL,
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_especialidades_nome_nao_vazio CHECK (btrim(nome) <> ''),
    CONSTRAINT ck_especialidades_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    ),
    CONSTRAINT uq_especialidades_clinica_id UNIQUE (clinica_id, id)
);

CREATE UNIQUE INDEX uq_especialidades_nome_ativo
    ON public.especialidades (clinica_id, lower(btrim(nome)))
    WHERE ativo = TRUE;

-- 4. Usuários (Senha temporária + troca obrigatória no 1o login + revogação por versao_token)
CREATE TABLE public.usuarios (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    nome VARCHAR(150) NOT NULL,
    email VARCHAR(150) NOT NULL,
    senha_hash VARCHAR(255) NOT NULL,
    deve_trocar_senha BOOLEAN NOT NULL DEFAULT TRUE,
    versao_token INT NOT NULL DEFAULT 1,
    cargo VARCHAR(30) NOT NULL,
    is_admin BOOLEAN NOT NULL DEFAULT FALSE,
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_usuarios_cargo CHECK (cargo IN ('Profissional', 'Recepcionista', 'Administrador')),
    CONSTRAINT ck_usuarios_nome_nao_vazio CHECK (btrim(nome) <> ''),
    CONSTRAINT ck_usuarios_email_nao_vazio CHECK (btrim(email) <> ''),
    CONSTRAINT ck_usuarios_senha_hash_nao_vazio CHECK (btrim(senha_hash) <> ''),
    CONSTRAINT ck_usuarios_versao_token_positiva CHECK (versao_token >= 1),
    CONSTRAINT ck_usuarios_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    ),
    CONSTRAINT uq_usuarios_clinica_id UNIQUE (clinica_id, id)
);

CREATE UNIQUE INDEX uq_usuarios_email_clinica ON public.usuarios (clinica_id, lower(btrim(email)));

-- 5. Profissionais (Inativação lógica; token opcional para feed .ics)
CREATE TABLE public.profissionais (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    usuario_id UUID NOT NULL,
    especialidade_id UUID NOT NULL,
    registro_profissional VARCHAR(30),
    prefixo VARCHAR(10),
    token_feed_ics_hash VARCHAR(64),
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_profissionais_registro CHECK (registro_profissional IS NULL OR btrim(registro_profissional) <> ''),
    CONSTRAINT ck_profissionais_prefixo CHECK (prefixo IS NULL OR btrim(prefixo) <> ''),
    CONSTRAINT ck_profissionais_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    ),
    CONSTRAINT uq_profissionais_usuario UNIQUE (usuario_id),
    CONSTRAINT uq_profissionais_clinica_id UNIQUE (clinica_id, id),
    CONSTRAINT fk_profissionais_usuario_clinica
        FOREIGN KEY (clinica_id, usuario_id) REFERENCES public.usuarios(clinica_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_profissionais_especialidade_clinica
        FOREIGN KEY (clinica_id, especialidade_id) REFERENCES public.especialidades(clinica_id, id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX uq_profissionais_token_feed_ics
    ON public.profissionais (token_feed_ics_hash)
    WHERE token_feed_ics_hash IS NOT NULL;

-- 6. Procedimentos (Catálogo da clínica)
CREATE TABLE public.procedimentos (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    nome VARCHAR(100) NOT NULL,
    duracao_estimada_minutos INT NOT NULL DEFAULT 30,
    valor_base NUMERIC(10, 2) NOT NULL DEFAULT 0.00,
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_procedimentos_nome_nao_vazio CHECK (btrim(nome) <> ''),
    CONSTRAINT ck_procedimentos_duracao CHECK (duracao_estimada_minutos > 0),
    CONSTRAINT ck_procedimentos_valor CHECK (valor_base >= 0),
    CONSTRAINT ck_procedimentos_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    ),
    CONSTRAINT uq_procedimentos_clinica_id UNIQUE (clinica_id, id)
);

CREATE UNIQUE INDEX uq_procedimentos_nome_ativo
    ON public.procedimentos (clinica_id, lower(btrim(nome)))
    WHERE ativo = TRUE;

-- 7. Vínculos Profissional <-> Procedimento
CREATE TABLE public.profissional_procedimentos (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    profissional_id UUID NOT NULL,
    procedimento_id UUID NOT NULL,
    valor NUMERIC(10, 2) NOT NULL,
    duracao_minutos INT NOT NULL,
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_prof_proc_duracao CHECK (duracao_minutos > 0),
    CONSTRAINT ck_prof_proc_valor CHECK (valor >= 0),
    CONSTRAINT ck_prof_proc_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    ),
    CONSTRAINT uq_prof_proc_clinica_id UNIQUE (clinica_id, id),
    CONSTRAINT uq_prof_proc_par UNIQUE (clinica_id, profissional_id, procedimento_id),
    CONSTRAINT fk_prof_proc_profissional
        FOREIGN KEY (clinica_id, profissional_id) REFERENCES public.profissionais(clinica_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_prof_proc_procedimento
        FOREIGN KEY (clinica_id, procedimento_id) REFERENCES public.procedimentos(clinica_id, id) ON DELETE RESTRICT
);

-- 8. Clientes (Anonimização irreversível para LGPD)
CREATE TABLE public.clientes (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    nome VARCHAR(150) NOT NULL,
    telefone VARCHAR(20),
    cpf VARCHAR(14),
    email VARCHAR(150),
    id_telegram TEXT,
    data_nascimento DATE,
    genero VARCHAR(20),
    observacoes_anamnese TEXT,
    anonimizado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_clientes_nome_nao_vazio CHECK (btrim(nome) <> ''),
    CONSTRAINT ck_clientes_lgpd_consistente CHECK (
        (anonimizado_em IS NULL AND telefone IS NOT NULL)
        OR (
            anonimizado_em IS NOT NULL
            AND telefone IS NULL
            AND cpf IS NULL
            AND email IS NULL
            AND id_telegram IS NULL
            AND data_nascimento IS NULL
            AND genero IS NULL
            AND observacoes_anamnese IS NULL
        )
    ),
    CONSTRAINT ck_clientes_telefone_valido CHECK (
        telefone IS NULL OR char_length(regexp_replace(telefone, '[^0-9]', '', 'g')) BETWEEN 10 AND 15
    ),
    CONSTRAINT ck_clientes_cpf_valido CHECK (
        cpf IS NULL OR char_length(regexp_replace(cpf, '[^0-9]', '', 'g')) = 11
    ),
    CONSTRAINT ck_clientes_email_nao_vazio CHECK (email IS NULL OR btrim(email) <> ''),
    CONSTRAINT ck_clientes_telegram_nao_vazio CHECK (id_telegram IS NULL OR btrim(id_telegram) <> ''),
    CONSTRAINT uq_clientes_clinica_id UNIQUE (clinica_id, id)
);

CREATE UNIQUE INDEX uq_clientes_telefone_ativo
    ON public.clientes (clinica_id, regexp_replace(telefone, '[^0-9]', '', 'g'))
    WHERE anonimizado_em IS NULL AND telefone IS NOT NULL;

CREATE UNIQUE INDEX uq_clientes_telegram_ativo
    ON public.clientes (clinica_id, id_telegram)
    WHERE anonimizado_em IS NULL AND id_telegram IS NOT NULL;

CREATE INDEX idx_clientes_nome_ativo
    ON public.clientes (clinica_id, lower(btrim(nome)))
    WHERE anonimizado_em IS NULL;

-- 9. Indisponibilidades (Fonte nativa no PostgreSQL; DELETE físico)
CREATE TABLE public.indisponibilidades (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    profissional_id UUID NOT NULL,
    inicio TIMESTAMPTZ NOT NULL,
    fim TIMESTAMPTZ NOT NULL,
    motivo VARCHAR(150) NOT NULL DEFAULT 'Indisponível',
    se_repete BOOLEAN NOT NULL DEFAULT FALSE,
    frequencia VARCHAR(16), -- 'Daily', 'Weekly', 'Monthly', 'Yearly'
    repetir_ate TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_indisp_periodo CHECK (inicio < fim),
    CONSTRAINT ck_indisp_motivo CHECK (btrim(motivo) <> ''),
    CONSTRAINT ck_indisp_recorrencia CHECK (
        (se_repete = FALSE AND frequencia IS NULL AND repetir_ate IS NULL)
        OR (
            se_repete = TRUE
            AND frequencia IN ('Daily', 'Weekly', 'Monthly', 'Yearly')
            AND (repetir_ate IS NULL OR repetir_ate >= inicio)
        )
    ),
    CONSTRAINT fk_indisp_profissional
        FOREIGN KEY (clinica_id, profissional_id) REFERENCES public.profissionais(clinica_id, id) ON DELETE CASCADE
);

CREATE INDEX idx_indisponibilidades_busca
    ON public.indisponibilidades (clinica_id, profissional_id, inicio, fim);

-- 10. Agendamentos (Imutável por status; pagamento desacoplado; GiST anti-overbooking)
CREATE TABLE public.agendamentos (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    cliente_id UUID NOT NULL,
    profissional_id UUID NOT NULL,
    especialidade_id UUID NOT NULL,
    procedimento_id UUID NOT NULL,
    inicio TIMESTAMPTZ NOT NULL,
    fim TIMESTAMPTZ NOT NULL,
    duracao_minutos INT NOT NULL,
    valor_total NUMERIC(10, 2) NOT NULL,
    status VARCHAR(20) NOT NULL DEFAULT 'agendado',
    status_pagamento VARCHAR(20) NOT NULL DEFAULT 'pendente',
    motivo_contato TEXT,
    anotacoes_profissional TEXT,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em TIMESTAMPTZ,
    CONSTRAINT ck_agendamentos_periodo CHECK (inicio < fim),
    CONSTRAINT ck_agendamentos_duracao CHECK (duracao_minutos > 0),
    CONSTRAINT ck_agendamentos_valor CHECK (valor_total >= 0),
    CONSTRAINT ck_agendamentos_status CHECK (
        status IN ('agendado', 'confirmado', 'concluido', 'cancelado', 'faltou')
    ),
    CONSTRAINT ck_agendamentos_pagamento CHECK (
        status_pagamento IN ('pendente', 'pago', 'isento', 'estornado')
    ),
    CONSTRAINT fk_agendamentos_cliente
        FOREIGN KEY (clinica_id, cliente_id) REFERENCES public.clientes(clinica_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_agendamentos_profissional
        FOREIGN KEY (clinica_id, profissional_id) REFERENCES public.profissionais(clinica_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_agendamentos_especialidade
        FOREIGN KEY (clinica_id, especialidade_id) REFERENCES public.especialidades(clinica_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_agendamentos_procedimento
        FOREIGN KEY (clinica_id, procedimento_id) REFERENCES public.procedimentos(clinica_id, id) ON DELETE RESTRICT,
    CONSTRAINT fk_agendamentos_prof_proc
        FOREIGN KEY (clinica_id, profissional_id, procedimento_id)
        REFERENCES public.profissional_procedimentos(clinica_id, profissional_id, procedimento_id) ON DELETE RESTRICT,
    CONSTRAINT ex_agendamentos_sem_sobreposicao
        EXCLUDE USING gist (
            profissional_id WITH =,
            tstzrange(inicio, fim, '[)') WITH &&
        )
        WHERE (status IN ('agendado', 'confirmado'))
);

CREATE INDEX idx_agendamentos_grid ON public.agendamentos (clinica_id, profissional_id, inicio, fim);
CREATE INDEX idx_agendamentos_cliente ON public.agendamentos (clinica_id, cliente_id);

-- 11. Chaves de Integração (API Keys para n8n / Telegram / futuros bots)
CREATE TABLE public.chaves_integracao (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    nome VARCHAR(100) NOT NULL,
    prefixo VARCHAR(16) NOT NULL, -- Ex.: agk_live_a1b2c3d4
    chave_hash VARCHAR(64) NOT NULL,
    escopos TEXT[] NOT NULL,
    ultimo_uso_em TIMESTAMPTZ,
    ativo BOOLEAN NOT NULL DEFAULT TRUE,
    desativado_em TIMESTAMPTZ,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT ck_chaves_nome CHECK (btrim(nome) <> ''),
    CONSTRAINT ck_chaves_escopos CHECK (cardinality(escopos) > 0),
    CONSTRAINT uq_chaves_hash UNIQUE (chave_hash),
    CONSTRAINT ck_chaves_ativo_consistente CHECK (
        (ativo = TRUE AND desativado_em IS NULL)
        OR (ativo = FALSE AND desativado_em IS NOT NULL)
    )
);

CREATE INDEX idx_chaves_integracao_clinica ON public.chaves_integracao (clinica_id) WHERE ativo = TRUE;

-- 12. Chaves de Idempotência (Infraestrutura transversal de retry seguro)
CREATE TABLE public.chaves_idempotencia (
    id UUID PRIMARY KEY,
    clinica_id UUID REFERENCES public.clinicas(id) ON DELETE CASCADE,
    chave VARCHAR(200) NOT NULL,
    metodo VARCHAR(10) NOT NULL,
    rota VARCHAR(200) NOT NULL,
    hash_requisicao VARCHAR(64) NOT NULL,
    em_andamento BOOLEAN NOT NULL DEFAULT TRUE,
    status_http INT,
    corpo_resposta JSONB,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    expira_em TIMESTAMPTZ NOT NULL,
    CONSTRAINT ck_idemp_chave CHECK (btrim(chave) <> ''),
    CONSTRAINT ck_idemp_estado CHECK (
        (em_andamento = TRUE AND status_http IS NULL)
        OR (em_andamento = FALSE AND status_http IS NOT NULL)
    ),
    CONSTRAINT uq_idemp_escopo UNIQUE NULLS NOT DISTINCT (clinica_id, metodo, rota, chave)
);

CREATE INDEX idx_chaves_idempotencia_expira ON public.chaves_idempotencia (expira_em);

-- 13. Auditoria Centralizada (Schema dedicado; alimentada pelo EF Core Interceptor)
CREATE TABLE auditoria.registros (
    id UUID PRIMARY KEY,
    clinica_id UUID NOT NULL REFERENCES public.clinicas(id) ON DELETE RESTRICT,
    tabela VARCHAR(80) NOT NULL,
    registro_id UUID NOT NULL,
    tipo_alteracao CHAR(1) NOT NULL, -- 'I' (Insert), 'U' (Update), 'D' (Delete)
    dados_anteriores JSONB,
    dados_novos JSONB,
    data_auditoria TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    usuario_auditoria UUID,
    ator_tipo VARCHAR(20) NOT NULL,
    correlation_id VARCHAR(64),
    CONSTRAINT ck_auditoria_tipo_alteracao CHECK (tipo_alteracao IN ('I', 'U', 'D')),
    CONSTRAINT ck_auditoria_ator_tipo CHECK (ator_tipo IN ('usuario', 'integracao', 'sistema')),
    CONSTRAINT ck_auditoria_payload_consistente CHECK (
        (tipo_alteracao = 'I' AND dados_anteriores IS NULL AND dados_novos IS NOT NULL)
        OR (tipo_alteracao = 'U' AND dados_anteriores IS NOT NULL AND dados_novos IS NOT NULL)
        OR (tipo_alteracao = 'D' AND dados_anteriores IS NOT NULL AND dados_novos IS NULL)
    )
);

CREATE INDEX idx_auditoria_consulta ON auditoria.registros (clinica_id, data_auditoria DESC);
CREATE INDEX idx_auditoria_registro ON auditoria.registros (clinica_id, tabela, registro_id);
```

---

## 5. Design do Backend (.NET 10 + EF Core 10 + Clean Architecture)

### Camadas e Responsabilidades
- **`AgendAi.Domain`:** Entidades ricas com construtores privados + fábricas estáticas (`Criar`, `Reagendar`, `Anonimizar`, `AlterarStatus`, `AlterarPagamento`), invariantes de negócio e serviços puros de domínio (expansão de indisponibilidades recorrentes e cálculo de slots disponíveis). Zero dependência de EF Core ou ASP.NET.
- **`AgendAi.Application`:** Handlers explícitos por caso de uso (`Handler.HandleAsync(Command, ct)`), validadores `FluentValidation`, portas enxutas (`IUnitOfWork`, `ICurrentUser`, `IClock`) e `Result<T>` / `Error` para fluxos esperados (`Validation`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`).
- **`AgendAi.Infrastructure`:** `AgendAiDbContext` com **Global Query Filters** (`clinica_id`), `IEntityTypeConfiguration<T>` (incluindo `xmin` com `IsRowVersion()`), `AuditoriaSaveChangesInterceptor`, `PostgresExceptionMapper` (traduzindo `23P01`, `23505` e `DbUpdateConcurrencyException` em erros tipados), `PasswordHasher`, geração de JWT + hash SHA-256 de API Keys e `DatabaseSeeder` idempotente.
- **`AgendAi.API`:** Controllers finos convertendo `Result<T>` para `200/201/204` ou `ProblemDetails` (RFC 7807), filtro `[Idempotent]` (`IdempotentFilter`), autenticação dupla (`Bearer` + `X-Api-Key`), validação de `versao_token` e `troca_senha_obrigatoria`, Rate Limiting, Serilog, Health Checks (`/health/live`, `/health/ready`) e OpenAPI nativo + Scalar UI.

### Auditoria Automática com `AuditoriaSaveChangesInterceptor`
- Intercepta `SavingChangesAsync` no `AgendAiDbContext` dentro da **mesma transação SQL** da operação de negócio.
- Para cada entidade rastreada em estado `Added` (`'I'`), `Modified` (`'U'`) ou `Deleted` (`'D'`) — ignorando a própria `auditoria.registros` e ocultando campos sensíveis como `senha_hash` e `chave_hash`:
  - **`I`:** grava todas as propriedades novas em `dados_novos`.
  - **`U`:** compara `OriginalValue` vs. `CurrentValue` e serializa **somente as colunas alteradas** em `dados_anteriores` e `dados_novos` (se um usuário for inativado ou um cliente anonimizado, fica legível exatamente o que mudou).
  - **`D`:** grava o snapshot excluído em `dados_anteriores`.
- Preenche `usuario_auditoria`, `ator_tipo` (`usuario`, `integracao` ou `sistema`), `data_auditoria` e `correlation_id` diretamente de `ICurrentUser`.

### Motor de Agenda e Disponibilidade 100% PostgreSQL
1. **Janela e Fuso:** A API lê `clinica.Timezone` (ex.: `America/Sao_Paulo`), converte o período solicitado (`<= 45 dias`) com `TimeZoneInfo.FindSystemTimeZoneById` e consulta em paralelo no PostgreSQL:
   - `horarios_funcionamento` da clínica;
   - `agendamentos` do profissional com `status IN ('agendado', 'confirmado')` no intervalo;
   - `indisponibilidades` incidentes na janela (`inicio < janelaFim AND (se_repete = FALSE AND fim > janelaInicio OR se_repete = TRUE AND (repetir_ate IS NULL OR repetir_ate >= janelaInicio))`).
2. **Expansão Recorrente no Domínio:** Para cada indisponibilidade recorrente (`Daily`, `Weekly`, `Monthly`, `Yearly`), o algoritmo no Domínio gera as instâncias dentro de `[janelaInicio, janelaFim]` preservando o horário civil no timezone da clínica, limitando o horizonte máximo a 1 ano a partir do início original.
3. **Verificação e Sugestão de Horários:** O mesmo motor de domínio verifica conflito contra janelas da clínica, agendamentos e ocorrências expandidas de indisponibilidade, e sugere até `limite` (1 a 3) horários livres próximos em até 7 dias úteis quando o horário solicitado estiver ocupado.

### Autenticação Enxuta, Troca Obrigatória de Senha e API Keys
- **Humanos (Web e Mobile):**
  - **JWT único** com duração configurável (padrão recomendado: **8 horas**), contendo `sub`, `clinica_id`, `cargo`, `is_admin`, `profissional_id`, `versao_token` e `troca_senha_obrigatoria`.
  - **Criação e Reset pelo Admin:** Admin cria o usuário em `POST /api/usuarios` definindo uma senha temporária (ou deixando a API gerar uma aleatória e devolver uma única vez na resposta) com `deve_trocar_senha = TRUE`. O mesmo vale para `POST /api/usuarios/{id}/resetar-senha`, que além de definir nova senha temporária e marcar `deve_trocar_senha = TRUE`, incrementa `versao_token`.
  - **Primeiro Login (`deve_trocar_senha = TRUE`):** o JWT emitido carrega `troca_senha_obrigatoria = true`. Uma authorization policy bloqueia todos os endpoints operacionais (`403` com erro tipado `SenhaTrocaObrigatoria`) liberando apenas `GET /api/me` e `POST /api/auth/alterar-senha`. Após trocar a senha, a API marca `deve_trocar_senha = FALSE`, incrementa `versao_token` e retorna um **novo JWT completo**.
  - **Revogação real sem Refresh Token:** `versao_token` e `ativo` são conferidos contra o banco na validação da sessão (ou com cache curto/invalidação explícita); assim que um usuário é desativado ou tem a senha alterada/resetada, tokens antigos perdem validade imediatamente.
- **Integrações (`n8n` / Telegram):**
  - `ApiKeyAuthenticationHandler` lê `X-Api-Key`, calcula SHA-256, valida registro ativo em `chaves_integracao` e popula `clinica_id` e os escopos granulares permitidos (ex.: `agenda:ler`, `agendamentos:criar`, `clientes:resolver`).

### Idempotência & Proteção contra Race Conditions

#### Idempotência Transversal (`[Idempotent]` + `public.chaves_idempotencia`)
Em vez de duplicar colunas de idempotência em tabelas de domínio, a API utiliza um **filtro reutilizável (`IdempotentFilter`)** apoiado em `public.chaves_idempotencia`:
1. **Reserva atômica (sem `SELECT` prévio):** o filtro calcula o `SHA-256` do payload (`hash_requisicao`) e executa `INSERT INTO public.chaves_idempotencia (...) ON CONFLICT DO NOTHING` com `em_andamento = TRUE` e TTL (`expira_em`, ex.: 24 horas).
2. **Execução normal:** ao finalizar o controller/handler, atualiza `status_http`, `corpo_resposta` e `em_andamento = FALSE`. Em falhas inesperadas `5xx`, remove a trava para permitir nova tentativa segura do cliente.
3. **Conflito no `INSERT`:** lê o registro existente e decide deterministicamente:
   - `hash_requisicao` diferente → **`409 Conflict`** (*chave reutilizada com payload divergente*);
   - `em_andamento = TRUE` → **`409 Conflict`** (*requisição idêntica ainda em processamento*);
   - Concluída → devolve exatamente o `status_http` e `corpo_resposta` armazenados sem reexecutar a regra de negócio.

| Categoria de Endpoint | Rotas no Agend.AI v2 | Estratégia aplicada |
|---|---|---|
| **`[Idempotent]` (`Idempotency-Key`)** | `POST /api/agendamentos` *(obrigatório)*<br>`POST /api/me/indisponibilidades` *(recomendado)*<br>`POST /api/clinicas/registrar` *(opcional/recomendado)* | Filtro `[Idempotent]` em `public.chaves_idempotencia`. Evita duplicar bloqueios recorrentes e evita falso `409` em retry após resposta perdida na rede. |
| **Idempotentes por chave natural** | `POST /api/clientes/resolver`<br>`POST /api/me/procedimentos`<br>`POST /api/clientes/{id}/anonimizar` | Deduplicação pelos índices únicos (`telefone`, `id_telegram`, `(profissional_id, procedimento_id)`) ou estado terminal (`anonimizado_em IS NOT NULL` retorna `200`/`204`). |
| **Sem replay de segredo** | `POST /api/usuarios`<br>`POST /api/clinica/chaves-integracao` | **Nunca** gravam senhas temporárias nem API Keys em texto claro em `chaves_idempotencia`. `usuarios` é protegido pelo índice único de e-mail por clínica. |

#### Mapa das 6 Race Conditions e Defesas no PostgreSQL + EF Core 10

| # | Cenário de Concorrência | Defesa adotada |
|---|---|---|
| **1** | **Double booking (`agendamentos`):** dois `POST /api/agendamentos` ou `reagendar` no mesmo horário | Constraint `EXCLUDE USING gist` em `agendamentos` + `PostgresExceptionMapper` capturando SQLSTATE **`23P01`** (`exclusion_violation`) → `409 Conflict`. |
| **2** | **Agendamento × Indisponibilidade simultâneos:** médico bloqueia horário no instante em que a recepção agenda | **Advisory Lock transacional por profissional** (`SELECT pg_advisory_xact_lock(hashtextextended('agenda:' \|\| @profissionalId, 0));`) antes de validar disponibilidade e gravar; libera automaticamente no `COMMIT`/`ROLLBACK` sem travar outros profissionais. |
| **3** | **Lost Update (edição simultânea):** dois usuários editam o mesmo agendamento, cliente ou procedimento | **Optimistic Concurrency nativa do PostgreSQL com `xmin`** no EF Core (`builder.Property<uint>("xmin").IsRowVersion()`), convertendo `DbUpdateConcurrencyException` em **`409 Conflict`**. |
| **4** | **Criação concorrente por chave natural:** duas requisições paralelas em `POST /api/clientes/resolver` ou cadastros com mesmo nome/e-mail | Captura SQLSTATE **`23505`** (`unique_violation`): em `clientes/resolver`, relê o cliente recém-criado e devolve `200 OK`; nos demais cadastros, traduz para **`409 Conflict`**. |
| **5** | **Duplo clique simultâneo na mesma `Idempotency-Key`:** dois requests em milissegundos | `INSERT ... ON CONFLICT DO NOTHING` atômico em `public.chaves_idempotencia`. |
| **6** | **Troca/reset de senha ou desativação concorrente com request ativo** | Incremento atômico no SQL (`versao_token = versao_token + 1`) combinado com controle de concorrência via `xmin`. |

---

## 6. Mapa Completo de Endpoints RESTful (v2)

| Módulo | Método e Rota | Auth / Escopo | Finalidade principal |
|---|---|---|---|
| **Público / Onboarding** | `GET /api/clinicas/resolver?codigoIdentificador=` | Público (Rate Limited) | Resolve `id`, `nome`, `codigoIdentificador` e `timezone` para iniciar login |
| | `POST /api/clinicas/registrar` | Público (Rate Limited / `[Idempotent]` opcional) | Auto-cadastro completo de nova clínica + primeiro Administrador (já com `deve_trocar_senha = false`) |
| **Auth** | `POST /api/auth/login` | Público (Rate Limited) | Autentica na clínica por slug/id e emite JWT (`trocaSenhaObrigatoria` quando aplicável) |
| | `POST /api/auth/alterar-senha` | JWT (liberado mesmo se `troca_senha_obrigatoria`) | Valida senha atual/temporária, grava nova senha, limpa `deve_trocar_senha`, incrementa `versao_token` e devolve novo JWT |
| | `GET /api/me` | JWT | Retorna perfil, clínica (`timezone`, `tipoClinica`), `deveTrocarSenha` e permissões |
| **Clínica & Config** | `GET / PUT /api/clinica` | Admin | Consulta e atualiza dados e `timezone` da clínica |
| | `GET / PUT /api/clinica/horarios` | Auth / Admin | Consulta e define horários semanais de funcionamento |
| | `GET / POST / DELETE /api/clinica/chaves-integracao` | Admin | Gerencia API Keys para automações (exibe chave em texto claro uma única vez) |
| | `GET /api/clinica/auditoria` | Admin | Consulta paginada em `auditoria.registros` por período, tabela, tipo (`I`/`U`/`D`) ou registro |
| **Catálogo** | `GET / POST / PUT / DELETE /api/especialidades` | Auth / Admin | CRUD (inativação via `DELETE` lógico `ativo = false`) |
| | `GET / POST / PUT / DELETE /api/procedimentos` | Auth / Admin | CRUD do catálogo da clínica |
| **Usuários & Prof.** | `GET / POST / PUT / PATCH /api/usuarios` | Admin | Lista, cria usuário com senha temporária (`deve_trocar_senha = true`), edita cargo/admin ou ativa/inativa |
| | `POST /api/usuarios/{id}/resetar-senha` | Admin | Define nova senha temporária, marca `deve_trocar_senha = true` e incrementa `versao_token` |
| | `GET /api/profissionais` | JWT ou API Key | Lista profissionais agendáveis (filtro opcional `especialidadeId`) |
| | `GET /api/profissionais/{id}/procedimentos` | JWT ou API Key | Procedimentos ativos oferecidos pelo profissional |
| | `GET / POST / PATCH /api/me/procedimentos` | Profissional | Lista, vincula/reativa e altera valor/duração/disponibilidade |
| **Clientes & LGPD** | `GET / POST / PUT /api/clientes` | Recepção / Admin | CRUD e busca paginada de clientes |
| | `POST /api/clientes/resolver` | Recepção / API Key | Localiza por telefone ou cria cliente + vincula Telegram |
| | `POST /api/clientes/{id}/anonimizar` | Admin | Executa anonimização irreversível LGPD + registro em `auditoria.registros` |
| **Agenda nativa** | `GET /api/agenda/{profissionalId}` | Prof / Recepção | Eventos (agendamentos + indisponibilidades expandidas no período) |
| | `GET /api/profissionais/{id}/disponibilidade` | API Key / Auth | Valida horário e sugere até 3 alternativas próximas em PostgreSQL |
| | `POST / PUT / DELETE /api/me/indisponibilidades` | Profissional (`[Idempotent]` no `POST`) | Cria (com `Idempotency-Key` recomendada e advisory lock), edita (`xmin`) ou exclui bloqueio pontual/recorrente |
| | `GET /api/agenda/ics/{token}` | Token `.ics` | Feed iCalendar somente leitura opcional para apps externos |
| **Agendamentos** | `POST /api/agendamentos` | Prof / Recepção / API Key (`[Idempotent]` obrigatório) | Cria com `Idempotency-Key` + `pg_advisory_xact_lock` + constraint GiST + registro em `auditoria.registros` |
| | `GET /api/agendamentos/{id}` | Prof dono / Recepção | Detalhes completos do atendimento |
| | `PATCH /api/agendamentos/{id}/status` | Prof dono / Recepção | Transiciona `status` (`confirmado`, `concluido`, `cancelado`, `faltou`) com controle `xmin` |
| | `PATCH /api/agendamentos/{id}/pagamento` | Prof dono / Recepção | Desacoplado: atualiza `statusPagamento` (`pendente`, `pago`, `isento`, `estornado`) com controle `xmin` |
| | `PATCH /api/agendamentos/{id}/reagendar` | Prof dono / Recepção | Move `inicio`/`fim` validando disponibilidade (`pg_advisory_xact_lock`), GiST, `xmin` e `auditoria.registros` |
| **Overview & Receita** | `GET /api/me/overview` | Profissional | Resumo diário + receita mensal para Home do Mobile |
| | `GET /api/me/receitas/resumo` | Profissional | Faturamento recebido, estimado e por procedimento no mês |

---

## 7. Evolução do Web (`web/`) e do Mobile (`mobile/`)

### Web CRM (`web/`)
- **Estado servidor e HTTP:** adotar `@tanstack/react-query` (`QueryClient` com cache, invalidação automática após mutações e estados uniformes de erro/carregamento) e cliente HTTP único com tratamento de `ProblemDetails` e redirecionamento limpo em `401` ou `SenhaTrocaObrigatoria`.
- **Roteamento amigável:** migrar `/{clinicaUuid}/login` para **`/:codigoClinica/login`** (ex.: `/clinica-vitality/login`) + tela obrigatória `/trocar-senha` quando `deveTrocarSenha = true`.
- **Módulos completos:**
  1. **Agenda (FullCalendar):** visão diária/semanal/mensal, clique em evento para modal de **Detalhes, Reagendamento, Alteração de Status e Pagamento**; criação/edição de indisponibilidades diretamente na UI.
  2. **Clientes:** busca paginada, cadastro/edição, histórico de atendimentos e ação **Anonimizar (LGPD)** para Admin com diálogo de confirmação irreversível.
  3. **Catálogo:** gestão de Especialidades e Procedimentos (inativação/reativação).
  4. **Equipe & Usuários (Admin):** criação de usuário exibindo senha temporária gerada, botão **Resetar senha**, criação de perfil profissional e ativação/inativação.
  5. **Configurações & Auditoria (Admin):** dados da clínica, `timezone`, horários semanais, gestão de **API Keys** (`chaves_integracao`) e visualizador filtrável de **`auditoria.registros`** (mostrando `I`/`U`/`D`, autor, data e diff JSON).

### Mobile Profissional (`mobile/`) — Checklist de Portabilidade v1 → v2
- **Auth & 1º Login:** verificar `deveTrocarSenha` retornado por `/api/auth/login` e `/api/me`; caso `true`, redirecionar para tela dedicada de troca obrigatória de senha antes de liberar as `<Tabs>`. Manter armazenamento do JWT simples no `Expo SecureStore`.
- **Contratos & Pagamento:** adaptar DTOs para PK única `id` (em vez de `uuid`/`agendamentoUuid`); remover estados `pendente_integracao`/`falha_integracao`; em `DetalhesAgendamento`, adicionar ação independente para **Registrar pagamento / Estornar** além do status clínico.
- **Limpeza estrutural:** mover `mobile/app/(public)/clinic.tsx` e `login.tsx` para dentro de `mobile/src/features/auth/telas/`, deixando apenas adaptadores finos sob `mobile/app/`.
- **Preservar tudo que já funciona bem no v1:** `<Tabs>` sem flash branco, `ThemeProvider`, tema claro/escuro automático, ícones `Feather`, timeout de 15s via `AbortController` e revalidação silenciosa no foco.

---

## 8. Estratégia de Testes Automatizados & CI/CD

### Suíte de Testes (`api/tests/`)
- **`AgendAi.Domain.Tests` (unitários rápidos, zero I/O):**
  - Máquina de estados de `Agendamento` e independência de `status_pagamento`;
  - Algoritmo de expansão de `Indisponibilidade` recorrente (`Daily`, `Weekly`, `Monthly`, `Yearly`, anos bissextos, limite de 1 ano) no timezone da clínica;
  - Cálculo de slots livres em `MotorDisponibilidade`;
  - Invariantes de anonimização LGPD em `Cliente`.
- **`AgendAi.Integration.Tests` (`WebApplicationFactory` + `Testcontainers.PostgreSql`):**
  - Executa contra um PostgreSQL 16 real com as EF Migrations aplicadas;
  - Testa **isolamento cross-tenant** (clínica A tentando ler/alterar recurso da clínica B);
  - Testa **concorrência real com `Task.WhenAll`**:
    - 10 `POST /api/agendamentos` simultâneos para o mesmo horário (chaves diferentes) → **1 `201` e 9 `409`** pela constraint GiST (`23P01`), zero `500`;
    - 10 `POST /api/agendamentos` simultâneos com a **mesma `Idempotency-Key`** → apenas 1 agendamento criado e mesma resposta replayed;
    - `POST /api/agendamentos` + `POST /api/me/indisponibilidades` simultâneos no mesmo intervalo → **apenas 1 vence** via `pg_advisory_xact_lock`;
    - 5 `POST /api/clientes/resolver` simultâneos para o mesmo telefone → **1 cliente criado** (`23505` tratado), todos retornam o mesmo `clienteId` sem `500`;
    - 2 atualizações simultâneas com `xmin` desatualizado → a segunda falha com `409 Conflict` (`DbUpdateConcurrencyException`);
  - Testa **`deve_trocar_senha`** (bloqueio `403` até trocar senha) e **invalidação imediata por `versao_token`** após reset/desativação;
  - Testa **`AuditoriaSaveChangesInterceptor`** (verificando criação de registros `'I'`, `'U'` apenas com diff e `'D'` em `auditoria.registros`);
  - Testa **API Key de integração** (escopo permitido vs. bloqueado `403`).

### Pipeline CI (`.github/workflows/ci.yml`)
Acionado em todo `push` na `main` e em `pull_request`:
1. **Job `backend`:** `dotnet restore` → `dotnet build --no-restore` → `dotnet test` (unitários + integração com Testcontainers no runner Ubuntu).
2. **Job `web`:** `npm --prefix web ci` → `npm --prefix web run lint` → `npm --prefix web run build` (TypeScript + Vite).
3. **Job `mobile`:** `npm --prefix mobile ci` → `npm --prefix mobile run typecheck`.

---

## 9. Roadmap Faseado de Implementação (6 Marcos)

1. **Marco 1 — Fundação do Repositório v2:** Estrutura da solução .NET 10, `Domain` base (`Result<T>`, `Entity`), `AgendAiDbContext` EF Core 10 + `InitialMigration` (12 tabelas `public` incluindo `chaves_idempotencia` + `auditoria.registros` + GiST + `xmin` `IsRowVersion()` + `PostgresExceptionMapper`), `docker-compose.yml` (`db` com healthcheck, `api`, `web`, `n8n` em `automation`), Health Checks, Serilog estruturado, `DatabaseSeeder` idempotente, primeiro teste Testcontainers e CI verde.
2. **Marco 2 — Autenticação Enxuta, Auditoria & Segurança:** Login por slug, JWT + `versao_token`, fluxo obrigatório de troca de senha no 1º login, reset pelo Admin, `ApiKeyAuthenticationHandler`, `AuditoriaSaveChangesInterceptor`, Rate Limiting e `AutorizacaoService`.
3. **Marco 3 — Cadastros, Multi-tenancy & LGPD:** Onboarding de clínica (`POST /api/clinicas/registrar`), Horários de funcionamento, Especialidades, Catálogo de Procedimentos, Usuários/Profissionais, Clientes (com tratamento de concorrência `23505` no `/resolver`) + Anonimização LGPD e endpoint de consulta em `auditoria.registros`.
4. **Marco 4 — Core de Agenda Nativo & Concorrência:** Filtro `[Idempotent]` (`public.chaves_idempotencia`), `pg_advisory_xact_lock` por profissional, CRUD de Indisponibilidades + expansão recorrente no Domínio, Disponibilidade 100% PostgreSQL, Agendamentos (GiST + status + pagamento desacoplado + reagendamento auditado), suíte paralela `Task.WhenAll` em Testcontainers, Overview/Receitas e feed `.ics` opcional.
5. **Marco 5 — Web CRM Completo (`web/`) & Port do Mobile (`mobile/`):** Novo frontend em `web/` com TanStack Query e todos os módulos operacionais/administrativos (incluindo visualizador de auditoria e gestão de API Keys); port do app em `mobile/` para troca de senha obrigatória, pagamento desacoplado e novos contratos.
6. **Marco 6 — Automação Opcional & Acabamento de Portfólio:** Workflows n8n/Telegram atualizados para `X-Api-Key` sob `profiles: ["automation"]` + guia do `tailscale funnel` em `n8n/README.md`, ADRs em `docs/adr/`, OpenAPI/Scalar documentado e `README.md` de vitrine (diagramas, credenciais seed de demo e `docker compose up`).

---

## 10. Ganchos Comerciais Preservados (Sem Over-Engineering Agora)

| Futura demanda comercial | Onde o Agend.AI v2 já nasce preparado | O que só entraria depois (se houver validação) |
|---|---|---|
| **WhatsApp Business API** | Canal desacoplado via `chaves_integracao` + `POST /api/clientes/resolver`, disponibilidade e agendamento idempotente. | Cadastro Meta Embedded Signup, assinatura de webhook Meta, templates aprovados e introdução de **Transactional Outbox** para envio assíncrono de lembretes. |
| **Cobrança / Planos (SaaS)** | `clinicas` isolada como tenant raiz com flag `ativo`; fácil acoplar tabela `assinaturas` e policy de limite de plano. | Integração com Asaas/Stripe e tela de checkout/fatura. |
| **Publicação Mobile (Lojas)** | Arquitetura Expo Router limpa com `SecureStore` e contratos estabilizados pronta para build nativo. | Conta Google Play / Apple Developer, ícones/splash, `eas.json` e push notifications. |
