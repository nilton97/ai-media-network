CREATE TABLE agent_executions (
    id uuid NOT NULL,
    episode_id uuid,
    agent_key text NOT NULL,
    prompt_number integer NOT NULL,
    model text NOT NULL,
    input_tokens integer NOT NULL,
    output_tokens integer NOT NULL,
    cost numeric(14,6) NOT NULL,
    duration_ms integer NOT NULL,
    succeeded boolean NOT NULL,
    output text NOT NULL,
    error text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_agent_executions PRIMARY KEY (id)
);


CREATE TABLE ai_models (
    id uuid NOT NULL,
    provider character varying(40) NOT NULL,
    name text NOT NULL,
    input_price_per_million numeric(14,6) NOT NULL,
    output_price_per_million numeric(14,6) NOT NULL,
    is_enabled boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_ai_models PRIMARY KEY (id)
);


CREATE TABLE audit_logs (
    id uuid NOT NULL,
    user_name text NOT NULL,
    action text NOT NULL,
    target text NOT NULL,
    detail text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_audit_logs PRIMARY KEY (id)
);


CREATE TABLE brands (
    id uuid NOT NULL,
    network_id uuid NOT NULL,
    name text NOT NULL,
    theme text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_brands PRIMARY KEY (id)
);


CREATE TABLE costs (
    id uuid NOT NULL,
    channel_id uuid NOT NULL,
    episode_id uuid NOT NULL,
    category text NOT NULL,
    amount numeric(14,6) NOT NULL,
    detail text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_costs PRIMARY KEY (id)
);


CREATE TABLE networks (
    id uuid NOT NULL,
    name text NOT NULL,
    time_zone text NOT NULL,
    monthly_budget numeric(14,6) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_networks PRIMARY KEY (id)
);


CREATE TABLE niches (
    id uuid NOT NULL,
    network_id uuid NOT NULL,
    name text NOT NULL,
    description text NOT NULL,
    audience text NOT NULL,
    tone text NOT NULL,
    keywords text[] NOT NULL,
    forbidden_topics text[] NOT NULL,
    feed_urls text[] NOT NULL,
    editorial_rule text NOT NULL,
    requires_two_sources boolean NOT NULL,
    is_for_kids boolean NOT NULL,
    is_sensitive boolean NOT NULL,
    launch_wave integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_niches PRIMARY KEY (id)
);


CREATE TABLE outbox (
    id uuid NOT NULL,
    routing_key text NOT NULL,
    payload text NOT NULL,
    sent_at timestamp with time zone,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_outbox PRIMARY KEY (id)
);


CREATE TABLE programs (
    id uuid NOT NULL,
    network_id uuid NOT NULL,
    name text NOT NULL,
    description text NOT NULL,
    format character varying(40) NOT NULL,
    target_seconds integer NOT NULL,
    rounds integer NOT NULL,
    episode_budget numeric(14,6) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_programs PRIMARY KEY (id)
);


CREATE TABLE quality_checks (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    step_id uuid NOT NULL,
    rule text NOT NULL,
    passed boolean NOT NULL,
    is_blocking boolean NOT NULL,
    detail text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_quality_checks PRIMARY KEY (id)
);


CREATE TABLE users (
    id uuid NOT NULL,
    email text NOT NULL,
    password_hash text NOT NULL,
    role text NOT NULL,
    is_active boolean NOT NULL,
    failed_logins integer NOT NULL,
    locked_until timestamp with time zone,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_users PRIMARY KEY (id)
);


CREATE TABLE workers (
    id uuid NOT NULL,
    key text NOT NULL,
    name text NOT NULL,
    cron text NOT NULL,
    is_enabled boolean NOT NULL,
    max_concurrency integer NOT NULL,
    last_run_at timestamp with time zone,
    next_run_at timestamp with time zone,
    last_result text NOT NULL,
    run_requested boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_workers PRIMARY KEY (id)
);


CREATE TABLE agents (
    id uuid NOT NULL,
    key text NOT NULL,
    name text NOT NULL,
    ai_model_id uuid NOT NULL,
    max_output_tokens integer NOT NULL,
    timeout_seconds integer NOT NULL,
    is_enabled boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_agents PRIMARY KEY (id),
    CONSTRAINT fk_agents_ai_models_ai_model_id FOREIGN KEY (ai_model_id) REFERENCES ai_models (id) ON DELETE CASCADE
);


CREATE TABLE characters (
    id uuid NOT NULL,
    network_id uuid NOT NULL,
    brand_id uuid NOT NULL,
    name text NOT NULL,
    role text NOT NULL,
    personality text NOT NULL,
    seat text NOT NULL,
    voice text NOT NULL,
    voice_license text NOT NULL,
    ai_model_id uuid,
    "Version" integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_characters PRIMARY KEY (id),
    CONSTRAINT fk_characters_ai_models_ai_model_id FOREIGN KEY (ai_model_id) REFERENCES ai_models (id),
    CONSTRAINT fk_characters_brands_brand_id FOREIGN KEY (brand_id) REFERENCES brands (id) ON DELETE CASCADE
);


CREATE TABLE channels (
    id uuid NOT NULL,
    network_id uuid NOT NULL,
    brand_id uuid NOT NULL,
    niche_id uuid NOT NULL,
    name text NOT NULL,
    language text NOT NULL,
    translation_languages text[] NOT NULL,
    is_active boolean NOT NULL,
    monthly_budget numeric(14,6) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_channels PRIMARY KEY (id),
    CONSTRAINT fk_channels_brands_brand_id FOREIGN KEY (brand_id) REFERENCES brands (id) ON DELETE CASCADE,
    CONSTRAINT fk_channels_niches_niche_id FOREIGN KEY (niche_id) REFERENCES niches (id) ON DELETE CASCADE
);


CREATE TABLE topics (
    id uuid NOT NULL,
    niche_id uuid NOT NULL,
    title text NOT NULL,
    summary text NOT NULL,
    sources jsonb NOT NULL,
    relevance double precision NOT NULL,
    freshness double precision NOT NULL,
    confidence double precision NOT NULL,
    score double precision NOT NULL,
    fingerprint text NOT NULL,
    status character varying(40) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_topics PRIMARY KEY (id),
    CONSTRAINT fk_topics_niches_niche_id FOREIGN KEY (niche_id) REFERENCES niches (id) ON DELETE CASCADE
);


CREATE TABLE prompts (
    id uuid NOT NULL,
    agent_id uuid NOT NULL,
    number integer NOT NULL,
    system_prompt text NOT NULL,
    is_active boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_prompts PRIMARY KEY (id),
    CONSTRAINT fk_prompts_agents_agent_id FOREIGN KEY (agent_id) REFERENCES agents (id) ON DELETE CASCADE
);


CREATE TABLE program_characters (
    program_id uuid NOT NULL,
    character_id uuid NOT NULL,
    tv_program_id uuid,
    CONSTRAINT pk_program_characters PRIMARY KEY (program_id, character_id),
    CONSTRAINT fk_program_characters_characters_character_id FOREIGN KEY (character_id) REFERENCES characters (id) ON DELETE CASCADE,
    CONSTRAINT fk_program_characters_programs_tv_program_id FOREIGN KEY (tv_program_id) REFERENCES programs (id)
);


CREATE TABLE channel_programs (
    channel_id uuid NOT NULL,
    program_id uuid NOT NULL,
    CONSTRAINT pk_channel_programs PRIMARY KEY (channel_id, program_id),
    CONSTRAINT fk_channel_programs_channels_channel_id FOREIGN KEY (channel_id) REFERENCES channels (id) ON DELETE CASCADE,
    CONSTRAINT fk_channel_programs_programs_program_id FOREIGN KEY (program_id) REFERENCES programs (id) ON DELETE CASCADE
);


CREATE TABLE platform_accounts (
    id uuid NOT NULL,
    channel_id uuid NOT NULL,
    platform text NOT NULL,
    external_channel_id text NOT NULL,
    display_name text NOT NULL,
    protected_refresh_token text NOT NULL,
    last_used_at timestamp with time zone,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_platform_accounts PRIMARY KEY (id),
    CONSTRAINT fk_platform_accounts_channels_channel_id FOREIGN KEY (channel_id) REFERENCES channels (id) ON DELETE CASCADE
);


CREATE TABLE episodes (
    id uuid NOT NULL,
    channel_id uuid NOT NULL,
    program_id uuid NOT NULL,
    topic_id uuid NOT NULL,
    source_episode_id uuid,
    title text NOT NULL,
    angle text NOT NULL,
    author_note text NOT NULL,
    publish_at timestamp with time zone,
    status character varying(40) NOT NULL,
    contains_synthetic_media boolean,
    made_for_kids boolean,
    used_simulation boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_episodes PRIMARY KEY (id),
    CONSTRAINT fk_episodes_channel_programs_channel_id_program_id FOREIGN KEY (channel_id, program_id) REFERENCES channel_programs (channel_id, program_id) ON DELETE RESTRICT,
    CONSTRAINT fk_episodes_channels_channel_id FOREIGN KEY (channel_id) REFERENCES channels (id) ON DELETE CASCADE,
    CONSTRAINT fk_episodes_programs_program_id FOREIGN KEY (program_id) REFERENCES programs (id) ON DELETE CASCADE,
    CONSTRAINT fk_episodes_topics_topic_id FOREIGN KEY (topic_id) REFERENCES topics (id) ON DELETE CASCADE
);


CREATE TABLE slots (
    id uuid NOT NULL,
    channel_id uuid NOT NULL,
    program_id uuid NOT NULL,
    start_minute integer NOT NULL,
    duration_minutes integer NOT NULL,
    is_active boolean NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_slots PRIMARY KEY (id),
    CONSTRAINT fk_slots_channel_programs_channel_id_program_id FOREIGN KEY (channel_id, program_id) REFERENCES channel_programs (channel_id, program_id) ON DELETE CASCADE,
    CONSTRAINT fk_slots_channels_channel_id FOREIGN KEY (channel_id) REFERENCES channels (id) ON DELETE CASCADE,
    CONSTRAINT fk_slots_programs_program_id FOREIGN KEY (program_id) REFERENCES programs (id) ON DELETE CASCADE
);


CREATE TABLE approvals (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    step_id uuid NOT NULL,
    kind character varying(40) NOT NULL,
    status character varying(40) NOT NULL,
    decided_by text NOT NULL,
    decided_at timestamp with time zone,
    comment text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_approvals PRIMARY KEY (id),
    CONSTRAINT fk_approvals_episodes_episode_id FOREIGN KEY (episode_id) REFERENCES episodes (id) ON DELETE CASCADE
);


CREATE TABLE assets (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    kind text NOT NULL,
    storage_path text NOT NULL,
    origin text NOT NULL,
    license text NOT NULL,
    mime_type text NOT NULL,
    probe jsonb,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_assets PRIMARY KEY (id),
    CONSTRAINT fk_assets_episodes_episode_id FOREIGN KEY (episode_id) REFERENCES episodes (id) ON DELETE CASCADE
);


CREATE TABLE claims (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    text text NOT NULL,
    is_about_person boolean NOT NULL,
    verdict character varying(40) NOT NULL,
    reason text NOT NULL,
    evidence jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_claims PRIMARY KEY (id),
    CONSTRAINT fk_claims_episodes_episode_id FOREIGN KEY (episode_id) REFERENCES episodes (id) ON DELETE CASCADE
);


CREATE TABLE publishing_jobs (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    platform_account_id uuid,
    format text NOT NULL,
    status character varying(40) NOT NULL,
    publish_at timestamp with time zone,
    external_id text NOT NULL,
    url text NOT NULL,
    error text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_publishing_jobs PRIMARY KEY (id),
    CONSTRAINT fk_publishing_jobs_episodes_episode_id FOREIGN KEY (episode_id) REFERENCES episodes (id) ON DELETE CASCADE
);


CREATE TABLE scripts (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    number integer NOT NULL,
    title text NOT NULL,
    description text NOT NULL,
    tags text[] NOT NULL,
    lines jsonb NOT NULL,
    translations jsonb NOT NULL,
    is_approved boolean NOT NULL,
    created_by text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_scripts PRIMARY KEY (id),
    CONSTRAINT fk_scripts_episodes_episode_id FOREIGN KEY (episode_id) REFERENCES episodes (id) ON DELETE CASCADE
);


CREATE TABLE workflows (
    id uuid NOT NULL,
    episode_id uuid NOT NULL,
    status character varying(40) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_workflows PRIMARY KEY (id),
    CONSTRAINT fk_workflows_episodes_episode_id FOREIGN KEY (episode_id) REFERENCES episodes (id) ON DELETE CASCADE
);


CREATE TABLE metrics (
    id uuid NOT NULL,
    publishing_job_id uuid NOT NULL,
    day date NOT NULL,
    views bigint NOT NULL,
    minutes_watched double precision NOT NULL,
    average_view_percentage double precision NOT NULL,
    subscribers_gained integer NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_metrics PRIMARY KEY (id),
    CONSTRAINT fk_metrics_publishing_jobs_publishing_job_id FOREIGN KEY (publishing_job_id) REFERENCES publishing_jobs (id) ON DELETE CASCADE
);


CREATE TABLE steps (
    id uuid NOT NULL,
    workflow_id uuid NOT NULL,
    type character varying(40) NOT NULL,
    revision integer NOT NULL,
    status character varying(40) NOT NULL,
    attempts integer NOT NULL,
    lease_token uuid,
    lease_until timestamp with time zone,
    next_attempt_at timestamp with time zone,
    started_at timestamp with time zone,
    finished_at timestamp with time zone,
    feedback text NOT NULL,
    output text NOT NULL,
    error text NOT NULL,
    created_at timestamp with time zone NOT NULL,
    CONSTRAINT pk_steps PRIMARY KEY (id),
    CONSTRAINT fk_steps_workflows_workflow_id FOREIGN KEY (workflow_id) REFERENCES workflows (id) ON DELETE CASCADE
);


CREATE INDEX ix_agent_executions_episode_id ON agent_executions (episode_id);


CREATE INDEX ix_agents_ai_model_id ON agents (ai_model_id);


CREATE UNIQUE INDEX ix_agents_key ON agents (key);


CREATE UNIQUE INDEX ix_ai_models_provider_name ON ai_models (provider, name);


CREATE INDEX ix_approvals_episode_id ON approvals (episode_id);


CREATE INDEX ix_approvals_status ON approvals (status);


CREATE UNIQUE INDEX ix_approvals_step_id ON approvals (step_id);


CREATE INDEX ix_assets_episode_id ON assets (episode_id);


CREATE INDEX ix_audit_logs_created_at ON audit_logs (created_at);


CREATE UNIQUE INDEX ix_brands_network_id_name ON brands (network_id, name);


CREATE INDEX ix_channel_programs_program_id ON channel_programs (program_id);


CREATE INDEX ix_channels_brand_id ON channels (brand_id);


CREATE UNIQUE INDEX ix_channels_network_id_name ON channels (network_id, name);


CREATE INDEX ix_channels_niche_id ON channels (niche_id);


CREATE INDEX ix_characters_ai_model_id ON characters (ai_model_id);


CREATE INDEX ix_characters_brand_id ON characters (brand_id);


CREATE UNIQUE INDEX ix_characters_network_id_name ON characters (network_id, name);


CREATE INDEX ix_claims_episode_id ON claims (episode_id);


CREATE INDEX ix_costs_channel_id_created_at ON costs (channel_id, created_at);


CREATE INDEX ix_costs_episode_id ON costs (episode_id);


CREATE INDEX ix_episodes_channel_id_program_id ON episodes (channel_id, program_id);


CREATE UNIQUE INDEX ix_episodes_channel_id_publish_at ON episodes (channel_id, publish_at) WHERE publish_at is not null and status <> 'Cancelled';


CREATE INDEX ix_episodes_program_id ON episodes (program_id);


CREATE INDEX ix_episodes_status ON episodes (status);


CREATE INDEX ix_episodes_topic_id ON episodes (topic_id);


CREATE UNIQUE INDEX ix_metrics_publishing_job_id_day ON metrics (publishing_job_id, day);


CREATE UNIQUE INDEX ix_niches_network_id_name ON niches (network_id, name);


CREATE INDEX ix_outbox_created_at ON outbox (created_at) WHERE sent_at is null;


CREATE UNIQUE INDEX ix_platform_accounts_channel_id_platform ON platform_accounts (channel_id, platform);


CREATE INDEX ix_program_characters_character_id ON program_characters (character_id);


CREATE INDEX ix_program_characters_tv_program_id ON program_characters (tv_program_id);


CREATE UNIQUE INDEX ix_programs_network_id_name ON programs (network_id, name);


CREATE UNIQUE INDEX ix_prompts_agent_id_number ON prompts (agent_id, number);


CREATE UNIQUE INDEX ux_prompts_one_active ON prompts (agent_id) WHERE is_active;


CREATE UNIQUE INDEX ix_publishing_jobs_episode_id_format ON publishing_jobs (episode_id, format);


CREATE UNIQUE INDEX ix_scripts_episode_id_number ON scripts (episode_id, number);


CREATE UNIQUE INDEX ux_scripts_one_approved ON scripts (episode_id) WHERE is_approved;


CREATE INDEX ix_slots_channel_id_program_id ON slots (channel_id, program_id);


CREATE INDEX ix_slots_program_id ON slots (program_id);


CREATE INDEX ix_steps_status_lease_until ON steps (status, lease_until);


CREATE UNIQUE INDEX ix_steps_workflow_id_type_revision ON steps (workflow_id, type, revision);


CREATE UNIQUE INDEX ix_topics_niche_id_fingerprint ON topics (niche_id, fingerprint);


CREATE INDEX ix_topics_niche_id_status_score ON topics (niche_id, status, score);


CREATE UNIQUE INDEX ix_users_email ON users (email);


CREATE UNIQUE INDEX ix_workers_key ON workers (key);


CREATE UNIQUE INDEX ix_workflows_episode_id ON workflows (episode_id);



-- Regras que o EF Core não sabe exprimir.
CREATE EXTENSION IF NOT EXISTS btree_gist;

-- Dois programas não podem ocupar a mesma hora no mesmo canal, mesmo com pedidos simultâneos.
ALTER TABLE slots ADD CONSTRAINT ex_slots_no_overlap
    EXCLUDE USING gist (channel_id WITH =, int4range(start_minute, start_minute + duration_minutes) WITH &&) WHERE (is_active);
ALTER TABLE slots ADD CONSTRAINT ck_slots_week CHECK (start_minute >= 0 AND duration_minutes > 0 AND start_minute + duration_minutes <= 10080);

-- Um vídeo não pode ser marcado como publicado sem identificador externo.
ALTER TABLE publishing_jobs ADD CONSTRAINT ck_publishing_has_id CHECK (status NOT IN ('Published', 'Scheduled') OR external_id <> '');
CREATE UNIQUE INDEX ux_publishing_external ON publishing_jobs (external_id) WHERE external_id <> '';
