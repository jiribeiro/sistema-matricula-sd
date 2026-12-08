package turmas;

import com.fasterxml.jackson.databind.node.ObjectNode;
import software.amazon.awssdk.services.sqs.SqsClient;

import java.sql.Connection;
import java.sql.PreparedStatement;
import java.sql.ResultSet;
import java.sql.SQLException;
import java.time.Instant;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;

public class Outbox {

    private final Main.Banco banco;
    private final SqsClient sqs;
    private final Map<String, String> urlsDasFilas = new HashMap<>();

    Outbox(Main.Banco banco, SqsClient sqs) {
        this.banco = banco;
        this.sqs = sqs;
    }

    static void gravar(Connection c, String destino, String tipo, String correlationId, ObjectNode payload)
            throws SQLException {
        UUID messageId = UUID.randomUUID();

        ObjectNode envelope = Main.JSON.createObjectNode();
        envelope.put("messageId", messageId.toString());
        envelope.put("correlationId", correlationId);
        envelope.put("type", tipo);
        envelope.put("version", 1);
        envelope.put("occurredAt", Instant.now().toString());
        envelope.set("payload", payload);

        try (PreparedStatement ps = c.prepareStatement(
                "INSERT INTO outbox (id, destino, tipo, envelope) VALUES (?, ?, ?, ?)")) {
            ps.setObject(1, messageId);
            ps.setString(2, destino);
            ps.setString(3, tipo);
            ps.setString(4, envelope.toString());
            ps.executeUpdate();
        }
    }

    void publicarParaSempre() {
        while (true) {
            int enviadas = 0;
            try (Connection c = banco.abrir()) {
                c.setAutoCommit(false);
                try {
                    List<String[]> pendentes = new ArrayList<>();
                    try (PreparedStatement ps = c.prepareStatement(
                            "SELECT id, destino, envelope FROM outbox WHERE publicada_em IS NULL "
                                    + "ORDER BY criada_em LIMIT 10 FOR UPDATE SKIP LOCKED");
                         ResultSet rs = ps.executeQuery()) {
                        while (rs.next()) {
                            pendentes.add(new String[]{rs.getString(1), rs.getString(2), rs.getString(3)});
                        }
                    }

                    for (String[] p : pendentes) {
                        String url = urlsDasFilas.computeIfAbsent(p[1],
                                fila -> sqs.getQueueUrl(r -> r.queueName(fila)).queueUrl());
                        sqs.sendMessage(r -> r.queueUrl(url).messageBody(p[2]));

                        try (PreparedStatement ps = c.prepareStatement(
                                "UPDATE outbox SET publicada_em = now() WHERE id = ?::uuid")) {
                            ps.setString(1, p[0]);
                            ps.executeUpdate();
                        }
                        enviadas++;
                    }
                    c.commit();
                } catch (Exception e) {
                    c.rollback();
                    throw e;
                }
            } catch (Exception e) {
                Main.log("outbox: não consegui publicar (" + e.getMessage() + "), tentando de novo em 2s");
                Main.dormir(2000);
                continue;
            }

            if (enviadas == 0) {
                Main.dormir(500);
            }
        }
    }
}
