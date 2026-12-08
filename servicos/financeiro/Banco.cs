using System.Text.Json;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Npgsql;

sealed class Banco(string connectionString)
{
    public async Task<NpgsqlConnection> AbrirAsync(CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    public static NpgsqlCommand Comando(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, params object?[] valores)
    {
        var cmd = new NpgsqlCommand(sql, conn, tx);
        foreach (var valor in valores)
            cmd.Parameters.Add(new NpgsqlParameter { Value = valor ?? DBNull.Value });
        return cmd;
    }

    public static async Task<Banco> DoSegredoAsync(IAmazonSecretsManager secrets, string segredoId)
    {
        while (true)
        {
            try
            {
                var resposta = await secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = segredoId });
                using var json = JsonDocument.Parse(resposta.SecretString);
                var s = json.RootElement;

                var connectionString =
                    $"Host={s.GetProperty("host").GetString()};" +
                    $"Port={s.GetProperty("port").GetInt32()};" +
                    $"Database={s.GetProperty("dbname").GetString()};" +
                    $"Username={s.GetProperty("username").GetString()};" +
                    $"Password={s.GetProperty("password").GetString()}";

                Log.Info($"banco: {s.GetProperty("host").GetString()}/{s.GetProperty("dbname").GetString()}");
                return new Banco(connectionString);
            }
            catch (Exception e)
            {
                Log.Info($"segredo {segredoId} indisponível ({e.Message}), tentando de novo em 2s");
                await Task.Delay(2000);
            }
        }
    }
}

static class Inbox
{
    public static async Task<bool> JaProcessadaAsync(NpgsqlConnection conn, string messageId)
    {
        await using var cmd = Banco.Comando(conn, null,
            "SELECT 1 FROM mensagens_processadas WHERE message_id = $1", messageId);
        return await cmd.ExecuteScalarAsync() is not null;
    }

    public static async Task<bool> RegistrarAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string messageId, string tipo)
    {
        await using var cmd = Banco.Comando(conn, tx,
            "INSERT INTO mensagens_processadas (message_id, tipo) VALUES ($1, $2) ON CONFLICT DO NOTHING",
            messageId, tipo);
        return await cmd.ExecuteNonQueryAsync() == 1;
    }
}
