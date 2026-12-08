using System.Globalization;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.SecretsManager;
using Amazon.SQS;

var config = Config.DoAmbiente();

var sqsConfig = new AmazonSQSConfig();
var s3Config = new AmazonS3Config { ForcePathStyle = true };
var secretsConfig = new AmazonSecretsManagerConfig();
foreach (ClientConfig c in new ClientConfig[] { sqsConfig, s3Config, secretsConfig })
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
builder.Services.AddSingleton<IAmazonS3>(new AmazonS3Client(s3Config));
builder.Services.AddSingleton<Cobranca>();
builder.Services.AddSingleton<Comprovantes>();
builder.Services.AddHostedService<Consumidor>();
builder.Services.AddHostedService<PublicadorOutbox>();

var app = builder.Build();
app.MapGet("/health", () => Results.Ok("ok"));
app.Run();

record Config(
    string AwsEndpoint,
    string AwsRegiao,
    string FilaEntrada,
    string FilaMatricula,
    string Bucket,
    string SegredoDb,
    int GatewayLatenciaMs,
    double GatewayTaxaFalha)
{
    public static Config DoAmbiente() => new(
        Env("AWS_ENDPOINT_URL", ""),
        Env("AWS_REGION", "us-east-1"),
        Env("FILA_ENTRADA", "financeiro"),
        Env("FILA_MATRICULA", "matricula"),
        Env("BUCKET_COMPROVANTES", "matricula-comprovantes"),
        Env("SEGREDO_DB", "financeiro/db"),
        int.Parse(Env("GATEWAY_LATENCIA_MS", "1000")),
        double.Parse(Env("GATEWAY_TAXA_FALHA", "0"), CultureInfo.InvariantCulture));

    static string Env(string nome, string padrao) =>
        Environment.GetEnvironmentVariable(nome) is { Length: > 0 } valor ? valor : padrao;
}

static class Log
{
    static readonly string Instancia = Environment.MachineName;

    public static void Info(string texto) =>
        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [financeiro {Instancia}] {texto}");
}
