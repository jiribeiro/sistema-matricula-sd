using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;

sealed class Consumidor(IAmazonSQS sqs, Banco banco, Saga saga, Config config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        string? url = null;
        Log.Info($"consumindo a fila {config.FilaEntrada}");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                url ??= (await sqs.GetQueueUrlAsync(config.FilaEntrada, ct)).QueueUrl;

                var resposta = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
                {
                    QueueUrl = url,
                    MaxNumberOfMessages = 10,
                    WaitTimeSeconds = 20
                }, ct);

                foreach (var m in resposta.Messages ?? [])
                    await ProcessarAsync(url, m, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Log.Info($"erro ao ler a fila ({e.Message}), tentando de novo em 2s");
                await Task.Delay(2000, ct);
            }
        }
    }

    private async Task ProcessarAsync(string url, Message m, CancellationToken ct)
    {
        try
        {
            using var json = JsonDocument.Parse(m.Body);
            var envelope = json.RootElement;
            var messageId = Texto(envelope, "messageId");
            var tipo = Texto(envelope, "type");
            var payload = envelope.TryGetProperty("payload", out var p) ? p : default;
            var matriculaId = Texto(payload, "matriculaId");

            await using var conn = await banco.AbrirAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);

            int inserida;
            await using (var cmd = Banco.Comando(conn, tx,
                "INSERT INTO mensagens_processadas (message_id, tipo) VALUES ($1, $2) ON CONFLICT DO NOTHING",
                messageId, tipo))
            {
                inserida = await cmd.ExecuteNonQueryAsync(ct);
            }

            if (inserida == 0)
            {
                await tx.RollbackAsync(ct);
                Log.Info($"{matriculaId} {tipo} repetida (messageId {messageId}), ignorada");
            }
            else
            {
                switch (tipo)
                {
                    case "VagaReservada":
                        await saga.VagaReservadaAsync(conn, tx, matriculaId);
                        break;
                    case "VagaRecusada":
                        await saga.VagaRecusadaAsync(conn, tx, matriculaId, Texto(payload, "motivo"));
                        break;
                    case "CobrancaAprovada":
                        await saga.CobrancaAprovadaAsync(conn, tx, matriculaId, Texto(payload, "cobrancaId"));
                        break;
                    case "CobrancaRecusada":
                        await saga.CobrancaRecusadaAsync(conn, tx, matriculaId);
                        break;
                    default:
                        throw new InvalidOperationException($"tipo desconhecido: {tipo}");
                }
                await tx.CommitAsync(ct);
            }

            await sqs.DeleteMessageAsync(url, m.ReceiptHandle, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.Info($"falha ao processar mensagem {m.MessageId}: {e.Message} (vai voltar para a fila)");
        }
    }

    private static string Texto(JsonElement no, string campo) =>
        no.ValueKind == JsonValueKind.Object
        && no.TryGetProperty(campo, out var valor)
        && valor.ValueKind == JsonValueKind.String
            ? valor.GetString()!
            : throw new ArgumentException($"campo obrigatório ausente ou inválido: {campo}");
}
