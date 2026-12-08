CREATE TABLE turmas (
    id                TEXT PRIMARY KEY,
    nome              TEXT NOT NULL,
    vagas_totais      INT  NOT NULL CHECK (vagas_totais >= 0),
    vagas_disponiveis INT  NOT NULL CHECK (vagas_disponiveis >= 0),
    CHECK (vagas_disponiveis <= vagas_totais)
);

CREATE TABLE reservas (
    matricula_id  TEXT PRIMARY KEY,
    turma_id      TEXT        NOT NULL REFERENCES turmas (id),
    estado        TEXT        NOT NULL CHECK (estado IN ('RESERVADA', 'CONFIRMADA', 'LIBERADA')),
    criada_em     TIMESTAMPTZ NOT NULL DEFAULT now(),
    atualizada_em TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE mensagens_processadas (
    message_id    TEXT PRIMARY KEY,
    tipo          TEXT        NOT NULL,
    processada_em TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE TABLE outbox (
    id           UUID PRIMARY KEY,
    destino      TEXT        NOT NULL,
    tipo         TEXT        NOT NULL,
    envelope     TEXT        NOT NULL,
    criada_em    TIMESTAMPTZ NOT NULL DEFAULT now(),
    publicada_em TIMESTAMPTZ
);

CREATE INDEX ix_outbox_pendentes ON outbox (criada_em) WHERE publicada_em IS NULL;
