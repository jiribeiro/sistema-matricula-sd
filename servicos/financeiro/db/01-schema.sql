CREATE TABLE cobrancas (
    id            TEXT PRIMARY KEY,
    matricula_id  TEXT          NOT NULL UNIQUE,
    aluno_id      TEXT          NOT NULL,
    valor         NUMERIC(10,2) NOT NULL,
    estado        TEXT          NOT NULL CHECK (estado IN ('APROVADA', 'RECUSADA', 'ESTORNADA')),
    criada_em     TIMESTAMPTZ   NOT NULL DEFAULT now(),
    atualizada_em TIMESTAMPTZ   NOT NULL DEFAULT now()
);

CREATE TABLE comprovantes (
    id           SERIAL PRIMARY KEY,
    matricula_id TEXT        NOT NULL,
    situacao     TEXT        NOT NULL CHECK (situacao IN ('CONFIRMADA', 'CANCELADA')),
    s3_key       TEXT        NOT NULL,
    emitido_em   TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (matricula_id, situacao)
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
