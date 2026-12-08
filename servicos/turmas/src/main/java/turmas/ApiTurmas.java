package turmas;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.node.ArrayNode;
import com.fasterxml.jackson.databind.node.ObjectNode;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpHandler;

import java.io.IOException;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.sql.Connection;
import java.sql.PreparedStatement;
import java.sql.ResultSet;
import java.sql.SQLException;

public class ApiTurmas implements HttpHandler {

    private final Main.Banco banco;

    ApiTurmas(Main.Banco banco) {
        this.banco = banco;
    }

    @Override
    public void handle(HttpExchange troca) throws IOException {
        troca.getResponseHeaders().add("Access-Control-Allow-Origin", "*");
        troca.getResponseHeaders().add("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
        troca.getResponseHeaders().add("Access-Control-Allow-Headers", "Content-Type");

        try {
            switch (troca.getRequestMethod()) {
                case "OPTIONS" -> responder(troca, 204, null);
                case "GET" -> responder(troca, 200, listar());
                case "POST" -> criar(troca);
                default -> responder(troca, 405, erro("método não suportado"));
            }
        } catch (Exception e) {
            Main.log("api: erro (" + e.getMessage() + ")");
            responder(troca, 500, erro("erro interno"));
        }
    }

    private ArrayNode listar() throws SQLException {
        ArrayNode lista = Main.JSON.createArrayNode();
        try (Connection c = banco.abrir();
             PreparedStatement ps = c.prepareStatement(
                     "SELECT id, nome, vagas_totais, vagas_disponiveis FROM turmas ORDER BY nome, id");
             ResultSet rs = ps.executeQuery()) {
            while (rs.next()) {
                lista.addObject()
                        .put("id", rs.getString(1))
                        .put("nome", rs.getString(2))
                        .put("vagasTotais", rs.getInt(3))
                        .put("vagasDisponiveis", rs.getInt(4));
            }
        }
        return lista;
    }

    private void criar(HttpExchange troca) throws Exception {
        JsonNode corpo;
        try {
            corpo = Main.JSON.readTree(troca.getRequestBody());
        } catch (Exception e) {
            responder(troca, 400, erro("JSON inválido"));
            return;
        }

        String id = texto(corpo, "id");
        String nome = texto(corpo, "nome");
        int vagas = (corpo != null && corpo.path("vagas").isInt()) ? corpo.get("vagas").asInt() : 0;

        if (id == null || nome == null || vagas < 1 || vagas > 1000) {
            responder(troca, 400, erro("id, nome e vagas (de 1 a 1000) são obrigatórios"));
            return;
        }

        int inseridas;
        try (Connection c = banco.abrir();
             PreparedStatement ps = c.prepareStatement(
                     "INSERT INTO turmas (id, nome, vagas_totais, vagas_disponiveis) VALUES (?, ?, ?, ?) "
                             + "ON CONFLICT (id) DO NOTHING")) {
            ps.setString(1, id);
            ps.setString(2, nome);
            ps.setInt(3, vagas);
            ps.setInt(4, vagas);
            inseridas = ps.executeUpdate();
        }

        if (inseridas == 0) {
            responder(troca, 409, erro("já existe uma turma com o id " + id));
            return;
        }

        Main.log("turma " + id + " (" + nome + ") criada com " + vagas + " vagas");
        ObjectNode criada = Main.JSON.createObjectNode()
                .put("id", id)
                .put("nome", nome)
                .put("vagasTotais", vagas)
                .put("vagasDisponiveis", vagas);
        responder(troca, 201, criada);
    }

    private static String texto(JsonNode corpo, String campo) {
        if (corpo == null || !corpo.path(campo).isTextual()) {
            return null;
        }
        String valor = corpo.get(campo).asText().trim();
        return valor.isEmpty() ? null : valor;
    }

    private static ObjectNode erro(String mensagem) {
        return Main.JSON.createObjectNode().put("erro", mensagem);
    }

    private static void responder(HttpExchange troca, int status, JsonNode corpo) throws IOException {
        if (corpo == null) {
            troca.sendResponseHeaders(status, -1);
            troca.close();
            return;
        }
        byte[] bytes = corpo.toString().getBytes(StandardCharsets.UTF_8);
        troca.getResponseHeaders().add("Content-Type", "application/json; charset=utf-8");
        troca.sendResponseHeaders(status, bytes.length);
        try (OutputStream saida = troca.getResponseBody()) {
            saida.write(bytes);
        }
    }
}
