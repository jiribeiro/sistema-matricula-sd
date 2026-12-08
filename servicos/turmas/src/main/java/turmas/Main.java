package turmas;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.sun.net.httpserver.HttpServer;
import software.amazon.awssdk.services.secretsmanager.SecretsManagerClient;
import software.amazon.awssdk.services.sqs.SqsClient;

import java.net.InetSocketAddress;
import java.net.URI;
import java.sql.Connection;
import java.sql.DriverManager;
import java.sql.SQLException;
import java.time.LocalTime;
import java.time.format.DateTimeFormatter;

public class Main {

    static final ObjectMapper JSON = new ObjectMapper();

    private static final DateTimeFormatter HORA = DateTimeFormatter.ofPattern("HH:mm:ss.SSS");
    private static final String INSTANCIA = System.getenv().getOrDefault("HOSTNAME", "local");

    public static void main(String[] args) throws Exception {
        String filaEntrada = env("FILA_ENTRADA", "turmas");
        String filaMatricula = env("FILA_MATRICULA", "matricula");
        String segredoDb = env("SEGREDO_DB", "turmas/db");
        int porta = Integer.parseInt(env("PORTA", "8080"));

        String endpoint = System.getenv("AWS_ENDPOINT_URL");
        var sqsBuilder = SqsClient.builder();
        var secretsBuilder = SecretsManagerClient.builder();
        if (endpoint != null && !endpoint.isBlank()) {
            sqsBuilder.endpointOverride(URI.create(endpoint));
            secretsBuilder.endpointOverride(URI.create(endpoint));
        }
        SqsClient sqs = sqsBuilder.build();
        SecretsManagerClient secrets = secretsBuilder.build();

        Banco banco = lerSegredoDoBanco(secrets, segredoDb);
        log("banco: " + banco.url());

        HttpServer http = HttpServer.create(new InetSocketAddress(porta), 0);
        http.createContext("/health", troca -> {
            byte[] corpo = "ok".getBytes();
            troca.sendResponseHeaders(200, corpo.length);
            troca.getResponseBody().write(corpo);
            troca.close();
        });
        http.createContext("/turmas", new ApiTurmas(banco));
        http.start();

        new Thread(() -> new Outbox(banco, sqs).publicarParaSempre(), "outbox").start();
        new Consumidor(sqs, banco, filaEntrada, new Vagas(filaMatricula)).consumirParaSempre();
    }

    record Banco(String url, String usuario, String senha) {
        Connection abrir() throws SQLException {
            return DriverManager.getConnection(url, usuario, senha);
        }
    }

    static Banco lerSegredoDoBanco(SecretsManagerClient secrets, String id) {
        while (true) {
            try {
                String valor = secrets.getSecretValue(r -> r.secretId(id)).secretString();
                JsonNode s = JSON.readTree(valor);
                String url = "jdbc:postgresql://" + s.get("host").asText() + ":" + s.get("port").asInt()
                        + "/" + s.get("dbname").asText();
                return new Banco(url, s.get("username").asText(), s.get("password").asText());
            } catch (Exception e) {
                log("segredo " + id + " indisponível (" + e.getMessage() + "), tentando de novo em 2s");
                dormir(2000);
            }
        }
    }

    static void log(String texto) {
        System.out.println(LocalTime.now().format(HORA) + " [turmas " + INSTANCIA + "] " + texto);
    }

    static void dormir(long ms) {
        try {
            Thread.sleep(ms);
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    private static String env(String nome, String padrao) {
        String valor = System.getenv(nome);
        return (valor == null || valor.isBlank()) ? padrao : valor;
    }
}
