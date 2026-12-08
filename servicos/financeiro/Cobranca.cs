sealed class Cobranca(Banco banco, Config config)
{
    sealed class GatewayIndisponivelException : Exception;

    private async Task ChamarGatewayAsync(CancellationToken ct)
    {
        await Task.Delay(config.GatewayLatenciaMs, ct);
        if (Random.Shared.NextDouble() < config.GatewayTaxaFalha)
            throw new GatewayIndisponivelException();
    }

    public async Task CobrarAsync(string messageId, string matriculaId, string alunoId, decimal valor, CancellationToken ct)
    {
        await using (var conn = await banco.AbrirAsync(ct))
        {
            if (await Inbox.JaProcessadaAsync(conn, messageId))
            {
                Log.Info($"{matriculaId} CobrarTaxa repetida (messageId {messageId}), ignorada");
                return;
            }
        }

        Log.Info($"{matriculaId} chamando o gateway (R$ {valor:F2})...");
        var cobrancaId = "cob-" + Guid.NewGuid().ToString("N")[..8];
        string estado;
        try
        {
            await ChamarGatewayAsync(ct);
            estado = "APROVADA";
        }
        catch (GatewayIndisponivelException)
        {
            estado = "RECUSADA";
        }

        await using (var conn = await banco.AbrirAsync(ct))
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
            if (!await Inbox.RegistrarAsync(conn, tx, messageId, "CobrarTaxa"))
            {
                await tx.RollbackAsync(ct);
                Log.Info($"{matriculaId} CobrarTaxa já processada por outra réplica, ignorada");
                return;
            }

            await using (var cmd = Banco.Comando(conn, tx,
                "INSERT INTO cobrancas (id, matricula_id, aluno_id, valor, estado) VALUES ($1, $2, $3, $4, $5)",
                cobrancaId, matriculaId, alunoId, valor, estado))
            {
                await cmd.ExecuteNonQueryAsync(ct);
            }

            if (estado == "APROVADA")
                await Outbox.GravarAsync(conn, tx, config.FilaMatricula, "CobrancaAprovada", matriculaId,
                    new { matriculaId, cobrancaId, valor });
            else
                await Outbox.GravarAsync(conn, tx, config.FilaMatricula, "CobrancaRecusada", matriculaId,
                    new { matriculaId, motivo = "GATEWAY_INDISPONIVEL" });

            await tx.CommitAsync(ct);
        }

        Log.Info($"{matriculaId} cobrança {cobrancaId} {estado}");
    }

    public async Task EstornarAsync(string messageId, string matriculaId, CancellationToken ct)
    {
        string? cobrancaId;
        await using (var conn = await banco.AbrirAsync(ct))
        await using (var tx = await conn.BeginTransactionAsync(ct))
        {
            if (!await Inbox.RegistrarAsync(conn, tx, messageId, "EstornarCobranca"))
            {
                await tx.RollbackAsync(ct);
                Log.Info($"{matriculaId} EstornarCobranca repetida (messageId {messageId}), ignorada");
                return;
            }

            await using (var cmd = Banco.Comando(conn, tx,
                "UPDATE cobrancas SET estado = 'ESTORNADA', atualizada_em = now() " +
                "WHERE matricula_id = $1 AND estado = 'APROVADA' RETURNING id",
                matriculaId))
            {
                cobrancaId = (string?)await cmd.ExecuteScalarAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        Log.Info(cobrancaId is null
            ? $"{matriculaId} nada a estornar"
            : $"{matriculaId} cobrança {cobrancaId} ESTORNADA");
    }
}
