
CREATE TABLE matriculas (
    id                  TEXT PRIMARY KEY,
    aluno_id            TEXT        NOT NULL,
    turma_id            TEXT        NOT NULL,
    estado              TEXT        NOT NULL CHECK (estado IN
                            ('AGUARDANDO_VAGA', 'AGUARDANDO_PAGAMENTO', 'CONFIRMADA', 'CANCELADA')),
    motivo_cancelamento TEXT        CHECK (motivo_cancelamento IN
                            ('SEM_VAGAS', 'TURMA_INEXISTENTE', 'COBRANCA_RECUSADA', 'PRAZO_EXPIRADO')),
    cobranca_id         TEXT,
    prazo_pagamento     TIMESTAMPTZ,
    criada_em           TIMESTAMPTZ NOT NULL DEFAULT now(),
    atualizada_em       TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX ux_matriculas_aluno_turma_ativa
    ON matriculas (aluno_id, turma_id) WHERE estado <> 'CANCELADA';

CREATE INDEX ix_matriculas_prazo
    ON matriculas (prazo_pagamento) WHERE estado = 'AGUARDANDO_PAGAMENTO';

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
