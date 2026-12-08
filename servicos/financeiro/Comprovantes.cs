using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;

sealed class Comprovantes(IAmazonS3 s3, Banco banco, Config config)
{
    public async Task EmitirAsync(string messageId, string tipo, JsonElement payload, CancellationToken ct)
    {
        var matriculaId = Consumidor.Texto(payload, "matriculaId");
        var alunoId = Consumidor.Texto(payload, "alunoId");
        var turmaId = Consumidor.Texto(payload, "turmaId");

        string situacao, texto;
        if (tipo == "MatriculaConfirmada")
        {
            situacao = "CONFIRMADA";
            texto = $"Olá, {alunoId}! Sua matrícula {matriculaId} na turma {turmaId} foi CONFIRMADA. " +
                    "A taxa de matrícula foi paga.";
        }
        else
        {
            situacao = "CANCELADA";
            texto = $"Olá, {alunoId}. Sua matrícula {matriculaId} na turma {turmaId} foi CANCELADA: " +
                    Explicar(Consumidor.Texto(payload, "motivo"));
        }

        await using var conn = await banco.AbrirAsync(ct);

        if (await Inbox.JaProcessadaAsync(conn, messageId))
        {
            Log.Info($"{matriculaId} {tipo} repetida (messageId {messageId}), ignorada");
            return;
        }

        var chave = $"comprovantes/{matriculaId}-{situacao.ToLower()}.txt";
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = config.Bucket,
            Key = chave,
            ContentBody = texto
        }, ct);

        await using var tx = await conn.BeginTransactionAsync(ct);
        if (!await Inbox.RegistrarAsync(conn, tx, messageId, tipo))
        {
            await tx.RollbackAsync(ct);
            Log.Info($"{matriculaId} {tipo} já processada por outra réplica, ignorada");
            return;
        }

        await using (var cmd = Banco.Comando(conn, tx,
            "INSERT INTO comprovantes (matricula_id, situacao, s3_key) VALUES ($1, $2, $3) " +
            "ON CONFLICT (matricula_id, situacao) DO NOTHING",
            matriculaId, situacao, chave))
        {
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);

        Log.Info($"{matriculaId} comprovante {situacao} emitido para {alunoId} (s3://{config.Bucket}/{chave})");
    }

    private static string Explicar(string motivo) => motivo switch
    {
        "SEM_VAGAS" => "a turma não tem mais vagas.",
        "TURMA_INEXISTENTE" => "a turma informada não existe.",
        "COBRANCA_RECUSADA" => "não foi possível cobrar a taxa de matrícula.",
        "PRAZO_EXPIRADO" => "o pagamento não foi confirmado dentro do prazo. Se a taxa chegou a ser cobrada, ela será estornada.",
        _ => throw new ArgumentException($"motivo desconhecido: {motivo}")
    };
}
