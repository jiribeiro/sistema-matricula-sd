using Npgsql;

sealed class Saga(Config config)
{
    public async Task VagaReservadaAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string matriculaId)
    {
        string? alunoId;
        await using (var cmd = Banco.Comando(conn, tx,
            "UPDATE matriculas SET estado = 'AGUARDANDO_PAGAMENTO', " +
            "prazo_pagamento = now() + make_interval(secs => $2), atualizada_em = now() " +
            "WHERE id = $1 AND estado = 'AGUARDANDO_VAGA' RETURNING aluno_id",
            matriculaId, (double)config.PrazoPagamentoSegundos))
        {
            alunoId = (string?)await cmd.ExecuteScalarAsync();
        }

        if (alunoId is null)
        {
            Log.Info($"{matriculaId} VagaReservada ignorada (matrícula não estava aguardando vaga)");
            return;
        }

        await Outbox.GravarAsync(conn, tx, config.FilaFinanceiro, "CobrarTaxa", matriculaId,
            new { matriculaId, alunoId, valor = config.ValorTaxa });

        Log.Info($"{matriculaId} vaga reservada -> AGUARDANDO_PAGAMENTO (prazo {config.PrazoPagamentoSegundos}s), cobrança solicitada");
    }

    public async Task VagaRecusadaAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string matriculaId, string motivo)
    {
        if (!await CancelarAsync(conn, tx, matriculaId, "AGUARDANDO_VAGA", motivo))
            Log.Info($"{matriculaId} VagaRecusada ignorada (matrícula não estava aguardando vaga)");
    }

    public async Task CobrancaAprovadaAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string matriculaId, string cobrancaId)
    {
        await using (var cmd = Banco.Comando(conn, tx,
            "UPDATE matriculas SET estado = 'CONFIRMADA', cobranca_id = $2, atualizada_em = now() " +
            "WHERE id = $1 AND estado = 'AGUARDANDO_PAGAMENTO' RETURNING aluno_id, turma_id",
            matriculaId, cobrancaId))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (await r.ReadAsync())
            {
                var alunoId = r.GetString(0);
                var turmaId = r.GetString(1);
                await r.CloseAsync();

                await Outbox.GravarAsync(conn, tx, config.TopicoEventos, "MatriculaConfirmada", matriculaId,
                    new { matriculaId, alunoId, turmaId });
                Log.Info($"{matriculaId} CONFIRMADA");
                return;
            }
        }

        string? estado, motivo;
        await using (var cmd = Banco.Comando(conn, tx,
            "SELECT estado, motivo_cancelamento FROM matriculas WHERE id = $1", matriculaId))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync())
            {
                Log.Info($"{matriculaId} CobrancaAprovada para matrícula inexistente, ignorada");
                return;
            }
            estado = r.GetString(0);
            motivo = r.IsDBNull(1) ? null : r.GetString(1);
        }

        if (estado == "CANCELADA")
        {
            await Outbox.GravarAsync(conn, tx, config.FilaFinanceiro, "EstornarCobranca", matriculaId,
                new { matriculaId, cobrancaId, motivo });
            Log.Info($"{matriculaId} cobrança {cobrancaId} chegou ATRASADA (matrícula já {estado}/{motivo}), estorno solicitado");
        }
        else
        {
            Log.Info($"{matriculaId} CobrancaAprovada ignorada (estado {estado})");
        }
    }

    public async Task CobrancaRecusadaAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string matriculaId)
    {
        if (!await CancelarAsync(conn, tx, matriculaId, "AGUARDANDO_PAGAMENTO", "COBRANCA_RECUSADA"))
            Log.Info($"{matriculaId} CobrancaRecusada ignorada (matrícula não estava aguardando pagamento)");
    }

    public async Task ExpirarPrazosAsync(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        var expiradas = new List<(string Id, string AlunoId, string TurmaId)>();
        await using (var cmd = Banco.Comando(conn, tx,
            "UPDATE matriculas SET estado = 'CANCELADA', motivo_cancelamento = 'PRAZO_EXPIRADO', atualizada_em = now() " +
            "WHERE estado = 'AGUARDANDO_PAGAMENTO' AND prazo_pagamento < now() RETURNING id, aluno_id, turma_id"))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
                expiradas.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
        }

        foreach (var m in expiradas)
        {
            await Outbox.GravarAsync(conn, tx, config.TopicoEventos, "MatriculaCancelada", m.Id,
                new { matriculaId = m.Id, alunoId = m.AlunoId, turmaId = m.TurmaId, motivo = "PRAZO_EXPIRADO" });
            Log.Info($"{m.Id} CANCELADA (PRAZO_EXPIRADO)");
        }
    }

    private async Task<bool> CancelarAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        string matriculaId, string estadoEsperado, string motivo)
    {
        string alunoId, turmaId;
        await using (var cmd = Banco.Comando(conn, tx,
            "UPDATE matriculas SET estado = 'CANCELADA', motivo_cancelamento = $3, atualizada_em = now() " +
            "WHERE id = $1 AND estado = $2 RETURNING aluno_id, turma_id",
            matriculaId, estadoEsperado, motivo))
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync())
                return false;
            alunoId = r.GetString(0);
            turmaId = r.GetString(1);
        }

        await Outbox.GravarAsync(conn, tx, config.TopicoEventos, "MatriculaCancelada", matriculaId,
            new { matriculaId, alunoId, turmaId, motivo });
        Log.Info($"{matriculaId} CANCELADA ({motivo})");
        return true;
    }
}
