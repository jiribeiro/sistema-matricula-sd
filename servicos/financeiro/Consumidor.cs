using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;

sealed class Consumidor(IAmazonSQS sqs, Cobranca cobranca, Comprovantes comprovantes, Config config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        string? url = null;
        Log.Info($"consumindo a fila {config.FilaEntrada} (gateway: latência {config.GatewayLatenciaMs}ms, " +
                 $"taxa de falha {config.GatewayTaxaFalha * 100:0}%)");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                url ??= (await sqs.GetQueueUrlAsync(config.FilaEntrada, ct)).QueueUrl;

                var resposta = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
                {
                    QueueUrl = url,
                    MaxNumberOfMessages = 1,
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

            switch (tipo)
            {
                case "CobrarTaxa":
                    await cobranca.CobrarAsync(messageId, matriculaId, Texto(payload, "alunoId"), Valor(payload), ct);
                    break;
                case "EstornarCobranca":
                    await cobranca.EstornarAsync(messageId, matriculaId, ct);
                    break;
                case "MatriculaConfirmada":
                case "MatriculaCancelada":
                    await comprovantes.EmitirAsync(messageId, tipo, payload, ct);
                    break;
                default:
                    throw new InvalidOperationException($"tipo desconhecido: {tipo}");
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

    public static string Texto(JsonElement no, string campo) =>
        no.ValueKind == JsonValueKind.Object
        && no.TryGetProperty(campo, out var valor)
        && valor.ValueKind == JsonValueKind.String
            ? valor.GetString()!
            : throw new ArgumentException($"campo obrigatório ausente ou inválido: {campo}");

    private static decimal Valor(JsonElement payload) =>
        payload.TryGetProperty("valor", out var v) && v.ValueKind == JsonValueKind.Number && v.GetDecimal() > 0
            ? v.GetDecimal()
            : throw new ArgumentException("campo obrigatório ausente ou inválido: valor");
}
