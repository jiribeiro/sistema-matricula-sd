using System.Text.Json;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Npgsql;

static class Outbox
{
    public static async Task GravarAsync(NpgsqlConnection conn, NpgsqlTransaction tx,
        string destino, string tipo, string correlationId, object payload)
    {
        var messageId = Guid.NewGuid();
        var envelope = JsonSerializer.Serialize(new
        {
            messageId,
            correlationId,
            type = tipo,
            version = 1,
            occurredAt = DateTime.UtcNow,
            payload
        });

        await using var cmd = Banco.Comando(conn, tx,
            "INSERT INTO outbox (id, destino, tipo, envelope) VALUES ($1, $2, $3, $4)",
            messageId, destino, tipo, envelope);
        await cmd.ExecuteNonQueryAsync();
    }
}

sealed class PublicadorOutbox(Banco banco, IAmazonSQS sqs, IAmazonSimpleNotificationService sns) : BackgroundService
{
    private readonly Dictionary<string, string> _urlsDasFilas = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var enviadas = 0;
            try
            {
                await using var conn = await banco.AbrirAsync(ct);
                await using var tx = await conn.BeginTransactionAsync(ct);

                var pendentes = new List<(Guid Id, string Destino, string Envelope)>();
                await using (var cmd = Banco.Comando(conn, tx,
                    "SELECT id, destino, envelope FROM outbox WHERE publicada_em IS NULL " +
                    "ORDER BY criada_em LIMIT 10 FOR UPDATE SKIP LOCKED"))
                await using (var r = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await r.ReadAsync(ct))
                        pendentes.Add((r.GetGuid(0), r.GetString(1), r.GetString(2)));
                }

                foreach (var p in pendentes)
                {
                    if (p.Destino.StartsWith("arn:aws:sns:"))
                        await sns.PublishAsync(p.Destino, p.Envelope, ct);
                    else
                        await sqs.SendMessageAsync(await UrlDaFilaAsync(p.Destino, ct), p.Envelope, ct);

                    await using var marcar = Banco.Comando(conn, tx,
                        "UPDATE outbox SET publicada_em = now() WHERE id = $1", p.Id);
                    await marcar.ExecuteNonQueryAsync(ct);
                    enviadas++;
                }

                await tx.CommitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Log.Info($"outbox: não consegui publicar ({e.Message}), tentando de novo em 2s");
                await Task.Delay(2000, ct);
                continue;
            }

            if (enviadas == 0)
                await Task.Delay(500, ct);
        }
    }

    private async Task<string> UrlDaFilaAsync(string fila, CancellationToken ct)
    {
        if (!_urlsDasFilas.TryGetValue(fila, out var url))
        {
            url = (await sqs.GetQueueUrlAsync(fila, ct)).QueueUrl;
            _urlsDasFilas[fila] = url;
        }
        return url;
    }
}
