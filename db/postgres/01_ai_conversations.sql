-- Conversaciones del asistente IA. Están separadas de los datos de negocio:
-- tienen otro patrón de crecimiento y de retención, y no comparten transacciones con SQL Server.
CREATE TABLE IF NOT EXISTS ai_conversations (
    id         uuid        PRIMARY KEY,
    username   text        NOT NULL,
    channel    text        NOT NULL DEFAULT 'web',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS ai_messages (
    id              bigserial   PRIMARY KEY,
    conversation_id uuid        NOT NULL REFERENCES ai_conversations(id) ON DELETE CASCADE,
    role            text        NOT NULL CHECK (role IN ('user', 'assistant', 'tool')),
    content         text        NOT NULL,
    tool_name       text,
    instance        text,       -- réplica de la API que generó el mensaje
    created_at      timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_ai_messages_conversation ON ai_messages (conversation_id, id);
CREATE INDEX IF NOT EXISTS ix_ai_conversations_user ON ai_conversations (username, updated_at DESC);
