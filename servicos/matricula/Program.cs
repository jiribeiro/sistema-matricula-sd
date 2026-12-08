using System.Globalization;
using Amazon;
using Amazon.Runtime;
using Amazon.SecretsManager;
using Amazon.SimpleNotificationService;
using Amazon.SQS;
using Npgsql;

var config = Config.DoAmbiente();

var sqsConfig = new AmazonSQSConfig();
var snsConfig = new AmazonSimpleNotificationServiceConfig();
var secretsConfig = new AmazonSecretsManagerConfig();
foreach (ClientConfig c in new ClientConfig[] { sqsConfig, snsConfig, secretsConfig })
{
    if (config.AwsEndpoint != "")
    {
        c.ServiceURL = config.AwsEndpoint;
        c.AuthenticationRegion = config.AwsRegiao;
    }
    else
    {
        c.RegionEndpoint = RegionEndpoint.GetBySystemName(config.AwsRegiao);
    }
}

var banco = await Banco.DoSegredoAsync(new AmazonSecretsManagerClient(secretsConfig), config.SegredoDb);

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton(config);
builder.Services.AddSingleton(banco);
builder.Services.AddSingleton<IAmazonSQS>(new AmazonSQSClient(sqsConfig));
builder.Services.AddSingleton<IAmazonSimpleNotificationService>(new AmazonSimpleNotificationServiceClient(snsConfig));
builder.Services.AddSingleton<Saga>();
builder.Services.AddHostedService<Consumidor>();
builder.Services.AddHostedService<PublicadorOutbox>();
builder.Services.AddHostedService<VerificadorDePrazo>();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();

app.MapGet("/health", () => Results.Ok("ok"));

app.MapGet("/matriculas", async (string? turmaId) =>
{
    var sql = "SELECT id, aluno_id, turma_id, estado, motivo_cancelamento, criada_em, atualizada_em FROM matriculas ";
    var filtrar = !string.IsNullOrWhiteSpace(turmaId);
    sql += filtrar ? "WHERE turma_id = $1 ORDER BY criada_em DESC LIMIT 200" : "ORDER BY criada_em DESC LIMIT 200";

    await using var conn = await banco.AbrirAsync();
    await using var cmd = filtrar ? Banco.Comando(conn, null, sql, turmaId) : Banco.Comando(conn, null, sql);
    await using var r = await cmd.ExecuteReaderAsync();

    var lista = new List<object>();
    while (await r.ReadAsync())
    {
        lista.Add(new
        {
            id = r.GetString(0),
            alunoId = r.GetString(1),
            turmaId = r.GetString(2),
            estado = r.GetString(3),
            motivoCancelamento = r.IsDBNull(4) ? null : r.GetString(4),
            criadaEm = r.GetDateTime(5),
            atualizadaEm = r.GetDateTime(6)
        });
    }
    return Results.Ok(lista);
});

app.MapPost("/matriculas", async (NovaMatricula pedido) =>
{
    if (string.IsNullOrWhiteSpace(pedido.AlunoId) || string.IsNullOrWhiteSpace(pedido.TurmaId))
        return Results.BadRequest(new { erro = "alunoId e turmaId são obrigatórios" });

    var id = "mat-" + Guid.NewGuid().ToString("N")[..8];

    try
    {
        await using var conn = await banco.AbrirAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var cmd = Banco.Comando(conn, tx,
            "INSERT INTO matriculas (id, aluno_id, turma_id, estado) VALUES ($1, $2, $3, 'AGUARDANDO_VAGA')",
            id, pedido.AlunoId, pedido.TurmaId))
        {
            await cmd.ExecuteNonQueryAsync();
        }

        await Outbox.GravarAsync(conn, tx, config.FilaTurmas, "ReservarVaga", id,
            new { matriculaId = id, alunoId = pedido.AlunoId, turmaId = pedido.TurmaId });

        await tx.CommitAsync();
    }
    catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
    {
        return Results.Conflict(new { erro = "o aluno já tem uma matrícula ativa nessa turma" });
    }

    Log.Info($"{id} recebida (aluno {pedido.AlunoId}, turma {pedido.TurmaId}) -> AGUARDANDO_VAGA");
    return Results.Accepted($"/matriculas/{id}", new { id, estado = "AGUARDANDO_VAGA" });
});

app.MapGet("/matriculas/{id}", async (string id) =>
{
    await using var conn = await banco.AbrirAsync();
    await using var cmd = Banco.Comando(conn, null,
        "SELECT aluno_id, turma_id, estado, motivo_cancelamento, criada_em, atualizada_em FROM matriculas WHERE id = $1",
        id);
    await using var r = await cmd.ExecuteReaderAsync();

    if (!await r.ReadAsync())
        return Results.NotFound();

    return Results.Ok(new
    {
        id,
        alunoId = r.GetString(0),
        turmaId = r.GetString(1),
        estado = r.GetString(2),
        motivoCancelamento = r.IsDBNull(3) ? null : r.GetString(3),
        criadaEm = r.GetDateTime(4),
        atualizadaEm = r.GetDateTime(5)
    });
});

app.Run();

record NovaMatricula(string? AlunoId, string? TurmaId);

record Config(
    string AwsEndpoint,
    string AwsRegiao,
    string FilaEntrada,
    string FilaTurmas,
    string FilaFinanceiro,
    string TopicoEventos,
    string SegredoDb,
    int PrazoPagamentoSegundos,
    decimal ValorTaxa)
{
    public static Config DoAmbiente() => new(
        Env("AWS_ENDPOINT_URL", ""),
        Env("AWS_REGION", "us-east-1"),
        Env("FILA_ENTRADA", "matricula"),
        Env("FILA_TURMAS", "turmas"),
        Env("FILA_FINANCEIRO", "financeiro"),
        Env("TOPICO_EVENTOS_ARN", "arn:aws:sns:us-east-1:000000000000:matricula-eventos"),
        Env("SEGREDO_DB", "matricula/db"),
        int.Parse(Env("PRAZO_PAGAMENTO_S", "15")),
        decimal.Parse(Env("VALOR_TAXA", "150.00"), CultureInfo.InvariantCulture));

    static string Env(string nome, string padrao) =>
        Environment.GetEnvironmentVariable(nome) is { Length: > 0 } valor ? valor : padrao;
}

static class Log
{
    static readonly string Instancia = Environment.MachineName;

    public static void Info(string texto) =>
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [matricula {Instancia}] {texto}");
}
